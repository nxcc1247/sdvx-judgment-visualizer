using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;

namespace VoltexScope {
    internal static class LogEventTime {
        internal const double MaxLeadSeconds=15,MaxAgeSeconds=90;
        internal static bool FromAge(double age,long nowStamp,out long stamp,out string reason){
            if(age < -MaxLeadSeconds){
                stamp=0;
                reason=string.Format(CultureInfo.InvariantCulture,"日志时间超前 {0:0.0} 秒（上限 {1:0} 秒）",-age,MaxLeadSeconds);
                return false;
            }
            if(age>=MaxAgeSeconds){
                stamp=0;
                reason=string.Format(CultureInfo.InvariantCulture,"事件已陈旧 {0:0.0} 秒（上限 {1:0} 秒）",age,MaxAgeSeconds);
                return false;
            }
            double clamped=age<0?0:age;
            stamp=nowStamp-(long)(clamped*Stopwatch.Frequency);
            reason=null;
            return true;
        }
        internal static bool FromWall(DateTime wall,DateTime now,long nowStamp,out long stamp,out string reason){
            return FromAge((now-wall).TotalSeconds,nowStamp,out stamp,out reason);
        }
        internal static bool FromTimeOfDay(TimeSpan clock,DateTime now,long nowStamp,out long stamp,out string reason){
            double age=(now.TimeOfDay-clock).TotalSeconds;
            if(age < -43200)age+=86400;
            else if(age>43200)age-=86400;
            return FromAge(age,nowStamp,out stamp,out reason);
        }
    }

    internal static class CaptureDiagnostics {
        const long MaxBytes=128*1024;
        static readonly object gate=new object();
        internal static string FilePath {get{return System.IO.Path.Combine(LocalTakes.Root,"capture-diagnostics.txt");}}
        internal static void RecordRejection(string kind,string reason,string logPath){
            try{
                lock(gate){
                    string file=FilePath;
                    Directory.CreateDirectory(LocalTakes.Root);
                    if(File.Exists(file) && new FileInfo(file).Length>MaxBytes){
                        byte[] all=File.ReadAllBytes(file);
                        int start=all.Length/2;
                        int nl=Array.IndexOf(all,(byte)'\n',start);
                        if(nl>=0 && nl+1<all.Length)start=nl+1;
                        using(var s=new FileStream(file,FileMode.Create,FileAccess.Write,FileShare.Read))
                            s.Write(all,start,all.Length-start);
                    }
                    string line=string.Format(CultureInfo.InvariantCulture,"[{0:yyyy-MM-dd HH:mm:ss.fff}] 拒绝{1}事件: {2} ({3}){4}",
                        DateTime.Now,kind,reason,logPath??"",Environment.NewLine);
                    File.AppendAllText(file,line,System.Text.Encoding.UTF8);
                }
                StudioLog.Write("SceneLog","拒绝"+kind+"事件: "+reason+" ("+(logPath??"")+")");
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    internal sealed class AutoTake {
        public readonly long Start;
        public string Path;
        public readonly List<Sample> Samples=new List<Sample>();
        long lastGood;
        bool interrupted;
        public AutoTake(long start){Start=start;}
        public void Receive(Sample sample){
            if(Samples.Count>=1000000){if(!interrupted){interrupted=true;lastGood=sample.Stamp;}return;}
            if(sample.Stamp<Start)return;
            if(sample.Mask<0){
                if(!interrupted && Samples.Count>0){
                    interrupted=true;lastGood=sample.Stamp;
                    Samples.Add(new Sample{Stamp=sample.Stamp,Baseline=true});
                }
                return;
            }
            if(interrupted){sample.Baseline=true;interrupted=false;}
            Samples.Add(sample);
        }
        // The scene opens before the music starts. Vote for a common offset across
        // same-lane presses distributed throughout the stage, then refine in that bin.
        struct Press {public int Lane;public double Time;}
        static int Lower(double[] times,double t){
            int i=Array.BinarySearch(times,t);return i<0?~i:i;
        }
        double MusicStart(Chart chart,out bool matched){
            const double min=-2,max=24,step=.025;
            var bins=new int[(int)((max-min)/step)+1];
            var presses=new List<Press>();int mask=0;
            foreach(var s in Samples){
                int down=s.Baseline?0:s.Mask&~mask;mask=s.Mask;
                for(int lane=0;lane<6;lane++)if((down&(1<<lane))!=0)
                    presses.Add(new Press{Lane=lane,Time=(s.Stamp-Start)/(double)Stopwatch.Frequency});
            }
            var targets=Enumerable.Range(0,6).Select(lane=>chart.Notes.Where(n=>n.Lane==lane && !n.Tick && !n.Segment)
                .Select(n=>n.Time).ToArray()).ToArray();
            var probe=new List<Press>();
            int stride=Math.Max(1,(presses.Count+299)/300);
            for(int j=0;j<presses.Count;j+=stride){
                var p=presses[j];var times=targets[p.Lane];probe.Add(p);
                for(int i=Lower(times,p.Time-max);i<times.Length && times[i]<=p.Time-min;i++){
                    int bin=(int)Math.Round((p.Time-times[i]-min)/step);
                    if(bin>=0 && bin<bins.Length)bins[bin]++;
                }
            }
            int best=1,peak=0;
            for(int i=1;i<bins.Length-1;i++){
                int votes=bins[i-1]+2*bins[i]+bins[i+1];
                if(votes>peak){peak=votes;best=i;}
            }
            double guess=min+best*step;
            var votesNear=new List<double>();
            foreach(var p in probe){
                var times=targets[p.Lane];int i=Lower(times,p.Time-guess);
                if(i>0 && (i==times.Length || Math.Abs(p.Time-guess-times[i-1])<Math.Abs(p.Time-guess-times[i])))i--;
                if(i<times.Length && Math.Abs(p.Time-times[i]-guess)<=.075)votesNear.Add(p.Time-times[i]);
            }
            int competing=0;
            for(int i=1;i<bins.Length-1;i++)if(Math.Abs(i-best)>4)
                competing=Math.Max(competing,bins[i-1]+2*bins[i]+bins[i+1]);
            matched=votesNear.Count>=6 && votesNear.Count>=probe.Count*.30 && peak>competing*1.08;
            if(!matched)return 6;
            votesNear.Sort();return votesNear[votesNear.Count/2];
        }
        public Chart Build(Chart chart,long end,GameGrades grades=null){
            if(grades==null && Samples.Count==0)throw new IOException("本局没有收到手台输入。");
            bool matched=false;
            double origin=grades==null?MusicStart(chart,out matched):grades.AudioOrigin;
            if(grades!=null)chart=grades.WithGeometry(chart);
            else{chart.AutoTiming=matched?"matched":"scene";chart.Estimated=true;}
            long stop=interrupted?Math.Min(end,lastGood):end;
            double length=(stop-Start)/(double)Stopwatch.Frequency-origin;
            chart.EndOfTake=Math.Max(.001,Math.Min(chart.Duration,length));
            bool first=true;
            foreach(var s in Samples){
                double at=(s.Stamp-Start)/(double)Stopwatch.Frequency-origin;
                if(at>chart.EndOfTake)break;
                chart.RecordKeys(at,s.Mask,first || s.Baseline,matched);
                chart.RecordKnobs(at,s.Knobs);first=false;
            }
            if(grades==null && chart.Keys.Count==0)throw new IOException("手台采样未覆盖游玩时段。");
            if(matched)chart.MarkMisses(chart.EndOfTake);
            return chart;
        }
    }
    internal sealed class SceneLog {
        readonly string path;
        readonly byte[] chunk=new byte[64*1024],partial=new byte[256];
        long offset;int pending;
        public SceneLog(string path,bool skipExisting){
            this.path=path;if(skipExisting && File.Exists(path))offset=new FileInfo(path).Length;
        }
        public void Read(Action<bool,long> change,Action<bool,long> demo=null){
            ReadLines((data,start,size)=>Parse(data,start,size,change,demo,path));
        }
        public void ReadGradeEvents(Action<string,long> change){
            ReadLines(delegate(byte[] data,int start,int size){
                if(size<40 || size>partial.Length || data[start]!='[')return;
                string line=System.Text.Encoding.UTF8.GetString(data,start,size).TrimEnd('\r');
                const string loading="] [sdvx_accuracy] Loading chart: vox='";
                const string result="] [sdvx_accuracy] Entered Score / Result Screen";
                string chart=null;
                if(line.IndexOf(loading,StringComparison.Ordinal)==13){
                    int from=13+loading.Length,to=line.IndexOf('\'',from);
                    if(to<=from)return;
                    chart=line.Substring(from,to-from);
                }else if(line.IndexOf(result,StringComparison.Ordinal)!=13)return;
                TimeSpan clock;
                if(!TimeSpan.TryParseExact(line.Substring(1,12),@"hh\:mm\:ss\.fff",CultureInfo.InvariantCulture,out clock))return;
                long stamp;string reason;
                if(LogEventTime.FromTimeOfDay(clock,DateTime.Now,Stopwatch.GetTimestamp(),out stamp,out reason))
                    change(chart,stamp);
                else CaptureDiagnostics.RecordRejection("成绩",reason,path);
            });
        }
        void ReadLines(Action<byte[],int,int> consume){
            if(!File.Exists(path))return;
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long length=f.Length;
                if(length<offset){offset=0;pending=0;}
                if(offset==length)return;
                f.Position=offset;
                // Snapshot EOF and bound work per poll even if an audio driver floods the log.
                long remaining=Math.Min(length-offset,2L*1024*1024);
                while(remaining>0){
                    int n=f.Read(chunk,0,(int)Math.Min(chunk.Length,remaining));
                    if(n==0)break;
                    int start=0;
                    while(start<n){
                        int newline=Array.IndexOf(chunk,(byte)'\n',start,n-start);
                        int size=(newline<0?n:newline)-start;
                        if(pending==0 && newline>=0){
                            consume(chunk,start,size);
                        }else{
                            if(pending+size<=partial.Length)Buffer.BlockCopy(chunk,start,partial,pending,size);
                            pending=Math.Min(partial.Length+1,pending+size);
                            if(newline>=0 && pending<=partial.Length)consume(partial,0,pending);
                        }
                        if(newline<0)break;
                        pending=0;start=newline+1;
                    }
                    offset+=n;remaining-=n;
                }
            }
        }
        static void Parse(byte[] bytes,int pos,int size,Action<bool,long> change,Action<bool,long> demo,string logPath){
            // Avoid decoding or allocating strings for high-frequency device warnings.
            if(size>0 && bytes[pos+size-1]=='\r')size--;
            if(size<38 || size>256 || bytes[pos]!='[' || bytes[pos+size-1]!='E')return;
            string line=System.Text.Encoding.ASCII.GetString(bytes,pos,size);
            bool demoStart=line.EndsWith(":Attach: in DEMO_GAME",StringComparison.Ordinal);
            bool isDemo=demoStart || line.EndsWith(":Detach: in DEMO_GAME",StringComparison.Ordinal);
            if(isDemo && demo==null)return;
            bool start=line.EndsWith(":Attach: in ALTERNATIVE_GAME_SCENE",StringComparison.Ordinal) ||
                line.EndsWith(":Attach: in GAME_SCENE",StringComparison.Ordinal);
            if(!isDemo && !start && !line.EndsWith(":Detach: in ALTERNATIVE_GAME_SCENE",StringComparison.Ordinal) &&
                !line.EndsWith(":Detach: in GAME_SCENE",StringComparison.Ordinal) &&
                !line.EndsWith(":Attach: in RESULT_SCENE",StringComparison.Ordinal))return;
            DateTime wall;
            if(!DateTime.TryParseExact(line.Substring(1,19),"yyyy/MM/dd HH:mm:ss",CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,out wall))return;
            long stamp;string reason;
            if(LogEventTime.FromWall(wall,DateTime.Now,Stopwatch.GetTimestamp(),out stamp,out reason)){
                if(isDemo)demo(demoStart,stamp);else change(start,stamp);
            }else CaptureDiagnostics.RecordRejection("场景",reason,logPath);
        }
    }
}
