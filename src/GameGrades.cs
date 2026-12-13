using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;

namespace VoltexScope {
    // Snapshot of the provider's per-note game results at the end of this stage.
    internal sealed class GameGrades {
        internal readonly List<Note> Notes=new List<Note>();
        internal double AudioOrigin;
        const int Header=36,Record=16;
        static readonly string[] Names={"NONE","ERROR (EARLY)","NEAR (EARLY)","CRITICAL (EARLY)",
            "S-CRITICAL (EARLY)","S-CRITICAL (HOLD/LASER)","S-CRITICAL (LATE)","CRITICAL (LATE)",
            "NEAR (LATE)","ERROR (LATE)","ERROR (MISS)"};

        internal static GameGrades Read(int pid,string chart,long start,long end){
            try{
                using(var map=MemoryMappedFile.OpenExisting(@"Local\VoltexStudio.Judgments.1."+pid,MemoryMappedFileRights.Read))
                using(var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
                    int seq=view.ReadInt32(0);
                    if(seq==0 || (seq&1)!=0 || view.Capacity<Header)return null;
                    int pathSize=view.ReadInt32(28),count=view.ReadInt32(32);
                    if(pathSize<=0 || pathSize>4096 || count<=0 || count>65536)return null;
                    int size=Header+pathSize+count*Record;
                    if(size>view.Capacity)return null;
                    var bytes=new byte[size];
                    if(view.ReadArray(0,bytes,0,size)!=size || view.ReadInt32(0)!=seq || BitConverter.ToInt32(bytes,0)!=seq)return null;
                    return Decode(bytes,chart,start,end);
                }
            }catch(FileNotFoundException){return null;}catch(IOException){return null;}
            catch(UnauthorizedAccessException){return null;}catch(ArgumentException){return null;}
        }
        internal static GameGrades Decode(byte[] bytes,string chart,long start,long end){
            if(bytes.Length<Header || BitConverter.ToInt32(bytes,4)!=0x314a5356)return null;
            long stage=BitConverter.ToInt64(bytes,8),clock=BitConverter.ToInt64(bytes,16),hz=Stopwatch.Frequency;
            float seconds=BitConverter.ToSingle(bytes,24);
            int pathSize=BitConverter.ToInt32(bytes,28),count=BitConverter.ToInt32(bytes,32);
            if(stage<start-3*hz || stage>end+2*hz || clock<Math.Max(stage,start) || clock>end+2*hz ||
                !(seconds>0 && seconds<=3600) || pathSize<=0 || pathSize>4096 || count<=0 || count>65536 ||
                bytes.Length!=Header+pathSize+count*Record)return null;
            string path=Encoding.UTF8.GetString(bytes,Header,pathSize).Replace('/','\\');
            if(!string.Equals(Path.GetFileName(path),Path.GetFileName(chart),StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(Path.GetDirectoryName(path)),Path.GetFileName(Path.GetDirectoryName(chart)),StringComparison.OrdinalIgnoreCase))return null;
            var grades=new GameGrades{AudioOrigin=(clock-start)/(double)hz-seconds};
            bool judged=false;
            for(int i=0;i<count;i++){
                int p=Header+pathSize+i*Record,lane=bytes[p],chip=bytes[p+1],grade=bytes[p+2];
                float target=BitConverter.ToSingle(bytes,p+4),hit=BitConverter.ToSingle(bytes,p+8),delta=BitConverter.ToSingle(bytes,p+12);
                if(lane>7 || chip>1 || chip==1 && lane>=6 || grade>=Names.Length ||
                    !(target>=0 && target<=3600) || grade!=0 && !(hit>=0 && hit<=3600 && Math.Abs(delta)<=60000))return null;
                var note=new Note{Time=target,End=target,Lane=lane,Tick=chip==0,Grade=Names[grade],ExportOrder=i};
                if(grade!=0){
                    judged=true;note.Hit=hit;
                    if(chip==1 && grade!=5 && grade!=10)note.Offset=delta;
                }
                grades.Notes.Add(note);
            }
            return judged?grades:null;
        }
        internal Chart WithGeometry(Chart vox){
            return new Chart(vox.Title,Notes.Concat(vox.Notes.Where(n=>!n.Chip && !n.Tick)).ToList(),true){
                VoxHash=vox.VoxHash,Stage=vox.Stage,Background=vox.Background,Camera=vox.StoredCamera,Tempo=vox.Tempo,Scroll=vox.Scroll,ReferenceBpm=vox.ReferenceBpm,Measures=vox.Measures,
                HiSpeed=vox.HiSpeed,FixedLane=vox.FixedLane,AutoTiming="game"
            };
        }
    }
}
