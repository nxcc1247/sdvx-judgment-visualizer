using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VoltexScope {
    internal sealed class SongAudio : IDisposable {
        readonly string alias="voltex"+Guid.NewGuid().ToString("N");
        string temporary;
        bool opened;
        public double Length {get;private set;}
        public bool IsOpen {get{return opened;}}
        // The studio's one volume, 0–100 %, for every track it plays: the song select preview and the music of demos and
        // replays. A change reaches the tracks already open at once.
        static int master=35;
        double gain=1.0;
        static readonly System.Collections.Generic.HashSet<SongAudio> playing=new System.Collections.Generic.HashSet<SongAudio>();
        internal static event EventHandler MasterVolumeChanged;
        internal static int MciVolume(int percent,double scale=1.0){
            int p=Math.Max(0,Math.Min(100,percent));
            if(p==0 || scale<=0)return 0;
            double v=p/100.0;
            return Math.Max(1,Math.Min(1000,(int)Math.Round(1000.0*v*v*scale)));
        }
        internal static int MasterVolume {
            get{return master;}
            set{
                int next=Math.Max(0,Math.Min(100,value));
                bool changed=next!=master;
                master=next;
                foreach(var track in new System.Collections.Generic.List<SongAudio>(playing))track.ApplyVolume();
                if(changed && MasterVolumeChanged!=null)MasterVolumeChanged(null,EventArgs.Empty);
            }
        }
        internal static void SaveMasterVolume(){
            var options=SoftwareOptions.Load();
            options.Volume=master;
            options.Save();
        }
        internal void SetGain(double scale){
            gain=Math.Max(0,Math.Min(1.0,scale));
            if(opened)ApplyVolume();
        }
        void ApplyVolume(){Command("setaudio "+alias+" volume to "+MciVolume(master,gain));} // MCI volume runs from 0 to 1000
        [DllImport("winmm.dll",CharSet=CharSet.Unicode)]
        static extern int mciSendString(string command,StringBuilder result,int size,IntPtr callback);
        [DllImport("winmm.dll",CharSet=CharSet.Unicode)]
        static extern bool mciGetErrorString(int error,StringBuilder text,int size);
        string Command(string command){
            var reply=new StringBuilder(256);
            int err=mciSendString(command,reply,reply.Capacity,IntPtr.Zero);
            if(err!=0){mciGetErrorString(err,reply,reply.Capacity);throw new IOException("音频播放失败 · "+reply);}
            return reply.ToString();
        }
        internal static void ReadWave(string archive,string output){
            using(var source=File.OpenRead(archive))using(var r=new BinaryReader(source)){
                if(source.Length<76)throw new InvalidDataException("2DX 文件过短。");
                source.Position=20;int count=r.ReadInt32();
                if(count<1 || count>(source.Length-72)/4)throw new InvalidDataException("无法读取 2DX 音轨目录。");
                source.Position=72;uint offset=r.ReadUInt32();source.Position=offset;
                if(r.ReadUInt32()!=0x39584432)throw new InvalidDataException("无法识别 2DX 音轨。");
                uint header=r.ReadUInt32(),size=r.ReadUInt32();
                long start=(long)offset+header;
                if(header<12 || size<12 || start+size>source.Length)throw new InvalidDataException("2DX 音轨长度无效。");
                source.Position=start;
                if(r.ReadUInt32()!=0x46464952 || r.ReadUInt32()>size-8 || r.ReadUInt32()!=0x45564157)
                    throw new InvalidDataException("本音轨缺少 WAVE 数据。");
                source.Position=start;
                using(var dest=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    var buffer=new byte[65536];
                    for(long left=size;left>0;){int n=source.Read(buffer,0,(int)Math.Min(left,buffer.Length));if(n==0)throw new EndOfStreamException();dest.Write(buffer,0,n);left-=n;}
                }
            }
        }
        public void Open(string file){
            Dispose();
            gain=1.0;
            if(string.IsNullOrEmpty(file))throw new FileNotFoundException("这份谱面缺少本地音频。");
            try{
                if(Path.GetExtension(file).Equals(".2dx",StringComparison.OrdinalIgnoreCase)){
                    temporary=Path.Combine(Path.GetTempPath(),alias+".wav");ReadWave(file,temporary);file=temporary;
                }
                Command("open \""+file+"\" type MPEGVideo alias "+alias);opened=true;
                Command("set "+alias+" time format milliseconds");
                ApplyVolume();playing.Add(this);
                Length=double.Parse(Command("status "+alias+" length"),CultureInfo.InvariantCulture)/1000;
                if(Length<=0)throw new IOException("音轨长度无效。");
            }catch{Dispose();throw;}
        }
        public double Position {get{return double.Parse(Command("status "+alias+" position"),CultureInfo.InvariantCulture)/1000;}}
        public void Play(double seconds,double until=-1){
            if(!opened || seconds>=Length)return;
            int ms=(int)Math.Round(Math.Max(0,seconds)*1000);
            string end=until>seconds && until<Length?" to "+(int)Math.Round(until*1000):"";
            Command("play "+alias+" from "+ms+end);
        }
        public void Pause(){if(opened)Command("stop "+alias);}
        public void Dispose(){
            playing.Remove(this);
            if(opened){mciSendString("close "+alias,null,0,IntPtr.Zero);opened=false;}
            if(temporary!=null){try{File.Delete(temporary);}catch(IOException){}temporary=null;}
            Length=0;
        }
    }
}
