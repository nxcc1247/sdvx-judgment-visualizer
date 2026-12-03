using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;

namespace VoltexScope {
    internal sealed class AutoTake {
        public readonly long Start;
        public string Path;
        public readonly List<Sample> Samples=new List<Sample>();
        long lastGood;
        bool interrupted;
        public AutoTake(long start){Start=start;}
        public void Receive(Sample sample){
            if(interrupted)return;
            if(sample.Mask<0 || Samples.Count>=1000000){
                if(Samples.Count!=0){interrupted=true;lastGood=sample.Stamp;}
                return;
            }
            if(sample.Stamp>=Start)Samples.Add(sample);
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
        readonly string path;long offset;string tail="";
        public SceneLog(string path,bool skipExisting){
            this.path=path;if(skipExisting && File.Exists(path))offset=new FileInfo(path).Length;
        }
        public void Read(Action<bool,long> change){
            if(!File.Exists(path))return;
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(f.Length<offset){offset=0;tail="";}
                if(offset==f.Length)return;
                f.Position=offset;
                var chunk=new byte[32768];int n;
                while((n=f.Read(chunk,0,chunk.Length))>0){
                    string[] lines=(tail+System.Text.Encoding.ASCII.GetString(chunk,0,n)).Split('\n');
                    tail=lines[lines.Length-1];if(tail.Length>65536)tail="";
                    for(int i=0;i<lines.Length-1;i++){
                        string line=lines[i].TrimEnd('\r');
                        bool start=line.EndsWith(":Attach: in ALTERNATIVE_GAME_SCENE") || line.EndsWith(":Attach: in GAME_SCENE");
                        if(!start && !line.EndsWith(":Detach: in ALTERNATIVE_GAME_SCENE") && !line.EndsWith(":Detach: in GAME_SCENE") &&
                            !line.EndsWith(":Attach: in RESULT_SCENE"))continue;
                        DateTime wall;
                        if(line.Length<21 || !DateTime.TryParseExact(line.Substring(1,19),"yyyy/MM/dd HH:mm:ss",CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeLocal,out wall))continue;
                        double age=(DateTime.Now-wall).TotalSeconds;
                        if(age>=-1 && age<90)change(start,Stopwatch.GetTimestamp()-(long)(age*Stopwatch.Frequency));
                    }
                    offset=f.Position;
                }
            }
        }
    }
}
