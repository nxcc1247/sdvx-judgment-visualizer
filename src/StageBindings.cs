using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace VoltexScope {
    // Read-only compatibility metadata from the same installation as the artwork.
    // Never load the game module. A different compiler layout simply yields no tables.
    internal sealed class StageBindings {
        internal sealed class Row {
            internal string Path,Pair;
            internal string[] Labels;
        }
        internal sealed class Export {
            internal string Movie;
            internal readonly List<Row> Rows=new List<Row>();
        }
        internal readonly List<Export> Movies=new List<Export>();
        readonly List<string> commands=new List<string>();
        readonly Dictionary<string,string> follow=new Dictionary<string,string>();
        internal int CommandCount {get{return commands.Count;}}
        internal string Follow(string motion){
            string next;return follow.TryGetValue(motion,out next)?next:null;
        }
        internal string Resolve(string key){
            int id;
            if(key.Length>1 && key[0]=='i' && int.TryParse(key.Substring(1),NumberStyles.None,CultureInfo.InvariantCulture,out id)
                && id<commands.Count)return commands[id];
            return key;
        }
        // Some special charts keep the ordinary background number in music_db.
        // Only accept a unique gate export covering every supplied address and slot.
        internal string GatePack(StageCue[] cues){
            var steps=cues.Where(e=>e.Kind=="EXMC_LABEL").ToArray();
            if(steps.Length==0)return null;
            int count=steps.Select(e=>e.Value).Distinct().Count();
            string found=null;
            foreach(var movie in Movies){
                if(movie.Rows.Count!=count || !movie.Movie.StartsWith("bg_",StringComparison.Ordinal) ||
                    !movie.Rows.Any(r=>r.Path=="usr_maingate/usr_gate"))continue;
                bool matches=true;
                foreach(var step in steps){
                    int index,slot;
                    if(string.IsNullOrEmpty(step.Value) || step.Value.Length!=9 || !step.Value.StartsWith("x0000",StringComparison.Ordinal) ||
                        !int.TryParse(step.Value.Substring(5),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out index) ||
                        index>=movie.Rows.Count || !Slot(step.Channel,out slot) || slot>=movie.Rows[index].Labels.Length ||
                        movie.Rows[index].Labels[slot]==null){matches=false;break;}
                }
                if(!matches)continue;
                string pack="exgate_"+movie.Movie.Substring(3);
                if(found!=null && found!=pack)return null;
                found=pack;
            }
            return found;
        }
        internal static bool Slot(string value,out int index){
            index=0;
            return !string.IsNullOrEmpty(value) && value[0]=='i' &&
                int.TryParse(value.Substring(1),NumberStyles.None,CultureInfo.InvariantCulture,out index);
        }
        // Short motion names in a transition are length-prefixed and constructed in
        // two adjacent string slots. A single motion or conflicting use vetoes reuse.
        static bool MotionName(byte[] b,int p,int end,string text,int slot){
            return text!=null && p>=6 && p<=end-17 && b[p-6]==0x41 && b[p-5]==0xb8 &&
                BitConverter.ToInt32(b,p-4)==text.Length && StageCue.Valid(text) &&
                b[p+7]==0x48 && b[p+8]==0x8d && b[p+9]==0x4c && b[p+10]==0x24 &&
                b[p+11]==slot && b[p+12]==0xe8;
        }
        internal static StageBindings Read(string graphics){
            try{
                string path=Path.Combine(graphics,"..","..","modules","soundvoltex.dll");
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    if(file.Length<512 || file.Length>64<<20)return new StageBindings();
                    using(var reader=new BinaryReader(file))return Parse(reader.ReadBytes((int)file.Length));
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
            return new StageBindings();
        }
        // Offsets below describe the PE32+ section headers and the local registration
        // record format. No file offset, base address or song number is assumed.
        internal static StageBindings Parse(byte[] bytes){
            var result=new StageBindings();
            if(bytes==null || bytes.Length<512 || bytes[0]!='M' || bytes[1]!='Z')return result;
            int pe=BitConverter.ToInt32(bytes,60);
            if(pe<64 || pe>bytes.Length-26 || BitConverter.ToUInt32(bytes,pe)!=0x4550 ||
                BitConverter.ToUInt16(bytes,pe+4)!=0x8664 || BitConverter.ToUInt16(bytes,pe+24)!=0x20b)return result;
            int sections=BitConverter.ToUInt16(bytes,pe+6),start=pe+24+BitConverter.ToUInt16(bytes,pe+20);
            if(sections>96 || start>bytes.Length-sections*40)return result;
            int code=0,end=0,data=0,limit=0;long codeDelta=0,dataDelta=0;
            for(int j=0;j<sections;j++){
                int s=start+j*40,at=BitConverter.ToInt32(bytes,s+20),size=BitConverter.ToInt32(bytes,s+16);
                if(at<0 || size<0 || at>bytes.Length-size)return result;
                long delta=(long)BitConverter.ToUInt32(bytes,s+12)-at;
                string name=Encoding.ASCII.GetString(bytes,s,8).TrimEnd('\0');
                if(name==".text"){code=at;end=at+size;codeDelta=delta;}
                if(name==".rdata"){data=at;limit=at+size;dataDelta=delta;}
            }
            if(code==0 || data==0)return result;
            Export current=null;
            int last=0,previousCommand=0;
            long firstSlot=0;
            var words=new Dictionary<int,string>();
            // The x64 initializer references constant names relative to the end of
            // each 7-byte address reference. Only accept bounded ASCII in .rdata.
            Func<int,string> word=p=>{
                if(p<code || p>end-7 || bytes[p]!=0x48 || bytes[p+1]!=0x8d || bytes[p+2]!=0x15)return null;
                long dest=p+7+codeDelta+BitConverter.ToInt32(bytes,p+3)-dataDelta;
                if(dest<data || dest>=limit)return null;
                int index=(int)dest;
                string found;if(words.TryGetValue(index,out found))return found;
                int stop=index;
                while(stop<limit && stop-index<=96 && bytes[stop]>=32 && bytes[stop]<=126)stop++;
                if(stop==limit || stop==index || bytes[stop]!=0)return null;
                found=Encoding.ASCII.GetString(bytes,index,stop-index);
                if(words.Count<32768)words[index]=found;
                return found;
            };
            for(int p=code;p<=end-24;p++){
                if(bytes[p]!=0x48)continue;
                string text=word(p);if(text==null)continue;
                if(result.follow.Count<1024 && (MotionName(bytes,p,end,text,0x50) || MotionName(bytes,p,end,text,0x48))){
                    string next=word(p+46),prior;
                    if(bytes[p+11]!=0x50 || !MotionName(bytes,p+46,end,next,0x70) ||
                        !next.StartsWith("Idle",StringComparison.Ordinal) ||
                        (long)BitConverter.ToInt32(bytes,p+13)!=46L+BitConverter.ToInt32(bytes,p+59))next=null;
                    if(result.follow.TryGetValue(text,out prior) && prior!=next)next=null;
                    result.follow[text]=next;
                }
                if(text.StartsWith("LIVE2D_",StringComparison.Ordinal) && StageCue.Valid(text)){
                    // Destination slots are 40 bytes apart. Cross-check explicit numbers
                    // as well, including builds which initialize some numbers separately.
                    int next=p+7;
                    if(bytes[next]==0xc7 && bytes[next+1]==5){
                        if(BitConverter.ToInt32(bytes,next+6)!=result.commands.Count)continue;
                        next+=10;
                    }else if(bytes[next]==0x89 && bytes[next+1]==0x1d)next+=6;
                    if(bytes[next]!=0x48 || bytes[next+1]!=0x8d || bytes[next+2]!=0x0d)continue;
                    long slot=(long)next+7+BitConverter.ToInt32(bytes,next+3);
                    if(result.commands.Count==0){
                        if(text!="LIVE2D_OFF")continue;
                        firstSlot=slot;
                    }
                    if(slot!=firstSlot+result.commands.Count*40 || result.commands.Count>=512 ||
                        result.commands.Count>0 && p-previousCommand>96)continue;
                    previousCommand=p;result.commands.Add(text.Substring(7));
                    continue;
                }
                if((text.StartsWith("bg_",StringComparison.Ordinal) || text.StartsWith("ar_",StringComparison.Ordinal)) &&
                    !text.EndsWith("_usr",StringComparison.Ordinal) && StageCue.Valid(text)){
                    current=new Export{Movie=text};last=p;continue;
                }
                if(current==null || p-last>768 || current.Rows.Count>=64 ||
                    !(text=="/" || text.Contains("usr_") || text.Contains("_usr")))continue;
                // Preserve the empty entries. The VOX operand is a slot index, even
                // when the corresponding label is 'out', 'loop' or a different inN.
                int pos=p+115;if(word(pos)==null)pos+=3;
                var labels=new List<string>();
                for(;labels.Count<64;pos+=20){
                    string value=word(pos);if(value==null)break;
                    if(value.Trim().Length==0)value=null;
                    else if(!IsLabel(value))break;
                    labels.Add(value);
                }
                if(!labels.Any(s=>s!=null))continue;
                if(current.Rows.Count==0){
                    if(result.Movies.Count>=256)break;
                    result.Movies.Add(current);
                }
                // A paired monitor shares one command row for its left and right instances.
                string pair=text.EndsWith("_R_usr",StringComparison.Ordinal)?word(p-20):null;
                if(pair!=null && pair!=text.Replace("_R_usr","_L_usr"))pair=null;
                current.Rows.Add(new Row{Path=text.Trim('/'),Pair=pair,Labels=labels.ToArray()});
                last=p;
            }
            if(result.commands.Count<2 || result.commands[1]!="ON")result.commands.Clear();
            return result;
        }
        static bool IsLabel(string value){
            if(value=="non" || value=="stop")return true;
            foreach(string prefix in new[]{"in","out","loop"})
                if(value.StartsWith(prefix,StringComparison.Ordinal) && value.Skip(prefix.Length).All(c=>c>='0' && c<='9'))return true;
            return false;
        }
    }
}
