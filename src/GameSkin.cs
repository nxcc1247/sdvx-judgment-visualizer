using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace VoltexScope {
    // Reads the locally installed game's own textures and fonts at run time.
    // Nothing is copied into the repository; without a game install the caller falls back to its own drawing.
    internal sealed class GameSkin : IDisposable {
        readonly string graphics;
        internal readonly Lazy<StageBindings> Bindings;
        internal GameSkin StageSkin(){return new GameSkin(graphics);}
        internal string GraphicsRoot {get{return graphics;}}
        readonly Dictionary<string,IfsArchive> archives=new Dictionary<string,IfsArchive>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,Bitmap> images=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly PrivateFontCollection fonts=new PrivateFontCollection();
        GameSkin(string graphics){
            this.graphics=graphics;
            Bindings=new Lazy<StageBindings>(()=>StageBindings.Read(graphics));
        }
        internal static GameSkin Open(string contentsRoot){
            if(string.IsNullOrEmpty(contentsRoot))return null;
            string dir=Path.Combine(contentsRoot,"data","graphics");
            if(!Directory.Exists(Path.Combine(dir,"ver06")))return null;
            var skin=new GameSkin(dir);
            string fontDir=Path.Combine(dir,"font");
            if(Directory.Exists(fontDir))
                foreach(var file in Directory.GetFiles(fontDir)){
                    try{skin.fonts.AddFontFile(file);}
                    catch(FileNotFoundException){} // a face GDI+ cannot read is simply not offered
                    catch(ExternalException){}
                }
            return skin;
        }
        internal FontFamily Family(string name){
            return fonts.Families.FirstOrDefault(f=>f.Name==name)??new FontFamily("Microsoft YaHei UI");
        }
        internal bool HasFamily(string name){return fonts.Families.Any(f=>f.Name==name);}
        // "ver06/game_notes:notes_BT_chip" names a texture inside an archive; "game_tex/tex_moon2_no" a loose PNG.
        internal Bitmap Image(string id,bool cache=true){
            Bitmap image;
            if(images.TryGetValue(id,out image))return image;
            try{
                int colon=id.IndexOf(':');
                if(colon<0){
                    string file=Path.Combine(graphics,id.Replace('/','\\')+".png");
                    if(File.Exists(file))using(var loaded=new Bitmap(file))image=new Bitmap(loaded);
                }else{
                    var archive=Archive(id.Substring(0,colon));
                    if(archive!=null)image=archive.Texture(id.Substring(colon+1));
                }
            }catch(IOException){image=null;}catch(InvalidDataException){image=null;}catch(ArgumentException){image=null;}
            if(cache)images[id]=image;
            return image;
        }
        internal IfsArchive Archive(string name){
            IfsArchive archive;
            if(archives.TryGetValue(name,out archive))return archive;
            string file=Path.Combine(graphics,name.Replace('/','\\')+".ifs");
            archive=File.Exists(file)?IfsArchive.Open(file):null;
            archives[name]=archive;
            return archive;
        }
        public void Dispose(){
            foreach(var image in images.Values)if(image!=null)image.Dispose();
            images.Clear();fonts.Dispose();
        }
    }

    // IFS: big-endian header, a KBinXML manifest of folders and (offset,size,time) entries, then the data blob.
    internal sealed class IfsArchive {
        const int Magic=unchecked((int)0x6CAD8F89),MaxManifest=64<<20,MaxSide=8192;
        readonly string path;
        readonly long blob,length;
        readonly Dictionary<string,KeyValuePair<long,int>> files=new Dictionary<string,KeyValuePair<long,int>>(StringComparer.Ordinal);
        Dictionary<string,KeyValuePair<string,int[]>> textures;
        string compression;
        IfsArchive(string path,long blob,long length){this.path=path;this.blob=blob;this.length=length;}
        static int BE(byte[] b,int o){return b[o]<<24|b[o+1]<<16|b[o+2]<<8|b[o+3];}
        internal static IfsArchive Open(string path){
            using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                var head=new byte[36];
                if(s.Read(head,0,36)!=36 || BE(head,0)!=Magic)throw new InvalidDataException("不是 IFS 文件：" + path);
                int version=head[4]<<8|head[5];long blob=(uint)BE(head,16);int manifest=version>1?36:20;
                if(blob<=manifest || blob-manifest>MaxManifest || blob>s.Length)throw new InvalidDataException("IFS 清单长度无效：" + path);
                var data=new byte[blob-manifest];s.Position=manifest;
                if(s.Read(data,0,data.Length)!=data.Length)throw new InvalidDataException("IFS 清单不完整：" + path);
                var archive=new IfsArchive(path,blob,s.Length);
                archive.Walk(KBin.Parse(data),"");
                return archive;
            }
        }
        static string Unescape(string n){
            n=n.Replace("_E",".").Replace("__","_");
            return n.Length>1 && n[0]=='_' && char.IsDigit(n[1])?n.Substring(1):n;
        }
        void Walk(KNode node,string prefix){
            foreach(var k in node.Kids){
                if(k.Name=="_info_" || k.Name=="_super_")continue;
                string name=prefix+Unescape(k.Name);
                if(k.Type==30 && k.Ints!=null && k.Ints.Length>=2){
                    long offset=k.Ints[0];int size=(int)k.Ints[1];
                    if(offset>=0 && size>=0 && blob+offset+size<=length)files[name]=new KeyValuePair<long,int>(offset,size);
                }else if(k.Kids.Count>0)Walk(k,name+"/"); // folders carry an s32 timestamp
            }
        }
        internal byte[] StageFile(string type,string key,int limit){
            if(type!="geo" && type!="afp")return null;
            var path=type+"/"+Md5(key);
            KeyValuePair<long,int> entry;
            return files.TryGetValue(path,out entry) && entry.Value<=limit?Read(path):null;
        }
        internal bool HasStageFile(string name){return files.ContainsKey("afp/"+Md5(name));}
        internal IEnumerable<string> StageNames(){
            const string path="afp/afplist.xml";
            KeyValuePair<long,int> entry;
            if(!files.TryGetValue(path,out entry) || entry.Value>1<<20)yield break;
            foreach(var item in KBin.Parse(Read(path)).Kids){
                string name;
                if(item.Attr.TryGetValue("name",out name) && name.Length<=128 && HasStageFile(name))yield return name;
            }
        }
        byte[] Read(string name){
            KeyValuePair<long,int> entry;
            if(!files.TryGetValue(name,out entry))return null;
            using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                var data=new byte[entry.Value];s.Position=blob+entry.Key;
                return s.Read(data,0,data.Length)==data.Length?data:null;
            }
        }
        static string Md5(string s){using(var m=MD5.Create())return string.Concat(m.ComputeHash(Encoding.ASCII.GetBytes(s)).Select(x=>x.ToString("x2")));}
        void IndexTextures(){
            textures=new Dictionary<string,KeyValuePair<string,int[]>>(StringComparer.Ordinal);
            var list=Read("tex/texturelist.xml");
            if(list==null)return;
            var doc=KBin.Parse(list);doc.Attr.TryGetValue("compress",out compression);
            foreach(var tex in doc.Kids.Where(k=>k.Name=="texture")){
                string format;tex.Attr.TryGetValue("format",out format);
                foreach(var img in tex.Kids.Where(k=>k.Name=="image")){
                    string name;var rect=img.Child("imgrect");
                    if(!img.Attr.TryGetValue("name",out name) || rect==null || rect.Ints==null || rect.Ints.Length<4)continue;
                    textures[name]=new KeyValuePair<string,int[]>(format,rect.Ints.Select(v=>(int)v).ToArray());
                }
            }
        }
        internal Bitmap Texture(string name){
            if(textures==null)IndexTextures();
            KeyValuePair<string,int[]> info;
            if(!textures.TryGetValue(name,out info) || info.Key!="argb8888rev" && info.Key!="dxt5")return null; // other GPU formats are not decoded
            int w=(info.Value[1]-info.Value[0])/2,h=(info.Value[3]-info.Value[2])/2;
            if(w<=0 || h<=0 || w>MaxSide || h>MaxSide)return null;
            var raw=Read("tex/"+Md5(name))??Read("tex/"+name);
            if(raw==null)return null;
            bool dxt=info.Key=="dxt5";
            int need=dxt?(w+3)/4*((h+3)/4)*16:w*h*4;
            byte[] pixels=raw;
            if(compression=="avslz"){
                if(raw.Length<8)return null;
                int full=BE(raw,0),packed=BE(raw,4);
                pixels=raw.Length==packed+8?AvsLz77.Decompress(raw,8,Math.Min(full,need+4096)):raw.Skip(8).ToArray();
            }
            if(pixels.Length<need)return null;
            if(dxt)return Dxt5.Decode(pixels,pixels.Length-need,w,h);
            var bmp=new Bitmap(w,h,PixelFormat.Format32bppArgb);
            var d=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{for(int y=0;y<h;y++)Marshal.Copy(pixels,pixels.Length-need+y*w*4,d.Scan0+y*d.Stride,w*4);}
            finally{bmp.UnlockBits(d);}
            return bmp;
        }
    }

    // BC3 (DXT5) blocks of 4x4 pixels: two alpha endpoints with 3-bit indices, then a 565 colour block with 2-bit
    // indices. The game's archives store every 16-bit word byte-swapped, so each pair is read high byte first.
    internal static class Dxt5 {
        internal static Bitmap Decode(byte[] data,int start,int w,int h){
            int bw=(w+3)/4,bh=(h+3)/4;
            var px=new int[w*h];var alpha=new int[8];var r=new int[4];var g=new int[4];var b=new int[4];
            for(int by=0;by<bh;by++)for(int bx=0;bx<bw;bx++){
                int o=start+(by*bw+bx)*16;
                int a0=At(data,o,0),a1=At(data,o,1);alpha[0]=a0;alpha[1]=a1;
                if(a0>a1)for(int i=1;i<7;i++)alpha[i+1]=((7-i)*a0+i*a1)/7;
                else{for(int i=1;i<5;i++)alpha[i+1]=((5-i)*a0+i*a1)/5;alpha[6]=0;alpha[7]=255;}
                ulong abits=0;for(int i=0;i<6;i++)abits|=(ulong)At(data,o,2+i)<<(8*i);
                int c0=At(data,o,8)|At(data,o,9)<<8,c1=At(data,o,10)|At(data,o,11)<<8;
                Rgb565(c0,out r[0],out g[0],out b[0]);Rgb565(c1,out r[1],out g[1],out b[1]);
                r[2]=(2*r[0]+r[1])/3;g[2]=(2*g[0]+g[1])/3;b[2]=(2*b[0]+b[1])/3;
                r[3]=(r[0]+2*r[1])/3;g[3]=(g[0]+2*g[1])/3;b[3]=(b[0]+2*b[1])/3;
                uint cbits=(uint)(At(data,o,12)|At(data,o,13)<<8|At(data,o,14)<<16|At(data,o,15)<<24);
                for(int i=0;i<16;i++){
                    int x=bx*4+(i&3),y=by*4+(i>>2);if(x>=w || y>=h)continue;
                    int c=(int)(cbits>>(2*i)&3);
                    px[y*w+x]=alpha[(int)(abits>>(3*i)&7)]<<24|r[c]<<16|g[c]<<8|b[c];
                }
            }
            var bmp=new Bitmap(w,h,PixelFormat.Format32bppArgb);
            var d=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{for(int y=0;y<h;y++)Marshal.Copy(px,y*w,d.Scan0+y*d.Stride,w);}
            finally{bmp.UnlockBits(d);}
            return bmp;
        }
        // byte i of the block at o, after undoing the word swap
        static int At(byte[] data,int o,int i){return data[o+(i^1)];}
        static void Rgb565(int v,out int r,out int g,out int b){
            r=v>>11&31;g=v>>5&63;b=v&31;r=r<<3|r>>2;g=g<<2|g>>4;b=b<<3|b>>2;
        }
    }

    internal static class AvsLz77 {
        // Flag byte per eight items: 1 = literal, 0 = 16-bit back reference (12-bit distance, 4-bit length + 3).
        internal static byte[] Decompress(byte[] input,int start,int limit){
            var o=new List<byte>(Math.Max(16,limit));int p=start;
            while(p<input.Length && o.Count<limit){
                int flag=input[p++];
                for(int bit=0;bit<8 && o.Count<limit;bit++){
                    if((flag>>bit&1)!=0){if(p>=input.Length)return o.ToArray();o.Add(input[p++]);continue;}
                    if(p+1>=input.Length)return o.ToArray();
                    int w=input[p]<<8|input[p+1];p+=2;
                    if(w==0)return o.ToArray();
                    int distance=w>>4,count=(w&15)+3;
                    for(int i=0;i<count;i++)o.Add(distance>o.Count?(byte)0:o[o.Count-distance]);
                }
            }
            return o.ToArray();
        }
    }

    internal sealed class KNode {
        public string Name;public int Type;public KNode Parent;
        public readonly List<KNode> Kids=new List<KNode>();
        public readonly Dictionary<string,string> Attr=new Dictionary<string,string>();
        public long[] Ints;public string Text;
        public KNode Child(string n){return Kids.FirstOrDefault(k=>k.Name==n);}
    }

    // Binary XML used by the game's manifests. Only the value kinds the texture lists need are kept.
    internal static class KBin {
        const string Chars="0123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghijklmnopqrstuvwxyz";
        const int MaxNodes=200000;
        static readonly Dictionary<int,int[]> Types=new Dictionary<int,int[]>(); // id -> element size, count, signed
        static KBin(){
            int[][] basic={new[]{2,1,1,1},new[]{3,1,1,0},new[]{4,2,1,1},new[]{5,2,1,0},new[]{6,4,1,1},new[]{7,4,1,0},new[]{8,8,1,1},new[]{9,8,1,0},
                new[]{12,1,4,0},new[]{13,4,1,0},new[]{14,4,1,2},new[]{15,8,1,2},new[]{48,1,16,1},new[]{49,1,16,0},new[]{50,2,8,1},new[]{51,2,8,0},
                new[]{52,1,1,0},new[]{53,1,2,0},new[]{54,1,3,0},new[]{55,1,4,0},new[]{56,1,16,0}};
            foreach(var t in basic)Types[t[0]]=new[]{t[1],t[2],t[3]};
            int id=16;
            foreach(int n in new[]{2,3,4})foreach(var e in new[]{new[]{1,1},new[]{1,0},new[]{2,1},new[]{2,0},new[]{4,1},new[]{4,0},new[]{8,1},new[]{8,0},new[]{4,2},new[]{8,2}})
                Types[id++]=new[]{e[0],n,e[1]};
        }
        static int BE(byte[] b,int o){return b[o]<<24|b[o+1]<<16|b[o+2]<<8|b[o+3];}
        static int Align(int v){return (v+3)&~3;}
        internal static KNode Parse(byte[] b){
            if(b.Length<12 || b[0]!=0xA0)throw new InvalidDataException("不是 KBinXML 数据。");
            bool packed=b[1]==0x42;
            Encoding text=b[2]==0xA0?Encoding.UTF8:Encoding.GetEncoding(932);
            int nodeLen=BE(b,4),np=8,nodeEnd=8+nodeLen;
            if(nodeLen<0 || nodeEnd+4>b.Length)throw new InvalidDataException("KBinXML 节点区越界。");
            int dataStart=nodeEnd+4,dataLen=BE(b,nodeEnd);
            if(dataLen<0 || dataStart+dataLen>b.Length)throw new InvalidDataException("KBinXML 数据区越界。");
            int dp=0,bp=0,wp=0,count=0;
            Func<int,int,byte[]> take=(at,size)=>{
                if(at<0 || size<0 || at+size>dataLen)throw new InvalidDataException("KBinXML 数据越界。");
                var r=new byte[size];Array.Copy(b,dataStart+at,r,0,size);return r;
            };
            Func<int,byte[]> grab=size=>{
                if(bp%4==0)bp=dp;if(wp%4==0)wp=dp;
                byte[] r;
                if(size==1){r=take(bp,1);bp+=1;}else if(size==2){r=take(wp,2);wp+=2;}else{r=take(dp,size);dp=Align(dp+size);}
                int trailing=Math.Max(bp,wp);if(dp<trailing)dp=Align(trailing);
                return r;
            };
            Func<byte[]> auto=()=>{var n=take(dp,4);int size=BE(n,0);dp+=4;var r=take(dp,size);dp=Align(dp+size);return r;};
            var root=new KNode{Name="#root"};var cur=root;
            while(np<nodeEnd){
                if(++count>MaxNodes)throw new InvalidDataException("KBinXML 节点过多。");
                int raw=b[np++];bool array=(raw&64)!=0;int type=raw&~64;
                if(type==190){if(cur.Parent==null)break;cur=cur.Parent;continue;}
                if(type==191)break;
                if(type==0)continue;
                string name;
                if(packed){
                    if(np>=nodeEnd)break;
                    int len=b[np++],bytes=(len*6+7)/8;
                    if(np+bytes>nodeEnd)throw new InvalidDataException("KBinXML 名称越界。");
                    var sb=new StringBuilder(len);
                    for(int i=0;i<len;i++){int acc=0;for(int k=0;k<6;k++){int bit=i*6+k;acc=acc<<1|((b[np+bit/8]>>(7-bit%8))&1);}sb.Append(Chars[acc]);}
                    np+=bytes;name=sb.ToString();
                }else{
                    int len=(b[np++]&~64)+1;
                    if(np+len>nodeEnd)throw new InvalidDataException("KBinXML 名称越界。");
                    name=Encoding.ASCII.GetString(b,np,len);np+=len;
                }
                if(type==46){cur.Attr[name]=text.GetString(auto()).TrimEnd('\0');continue;}
                var node=new KNode{Name=name,Type=type,Parent=cur};cur.Kids.Add(node);cur=node;
                if(type==1)continue;
                if(type==10){auto();continue;}
                if(type==11){node.Text=text.GetString(auto()).TrimEnd('\0');continue;}
                int[] t;
                if(!Types.TryGetValue(type,out t))throw new InvalidDataException("KBinXML 类型未知：" + type);
                var data=array?auto():grab(t[0]*t[1]);
                if(t[2]==2)continue; // floats are not needed by the texture lists
                int n=data.Length/t[0];node.Ints=new long[n];
                for(int i=0;i<n;i++){
                    long v=0;for(int k=0;k<t[0];k++)v=v<<8|data[i*t[0]+k];
                    if(t[2]==1 && t[0]<8 && (v>>(t[0]*8-1)&1)!=0)v-=1L<<(t[0]*8);
                    node.Ints[i]=v;
                }
            }
            return root.Kids.Count==1?root.Kids[0]:root;
        }
    }
}
