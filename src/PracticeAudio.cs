using System;
using System.IO;
using System.Text;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace VoltexScope {
    internal static class PracticeAudio {
        internal static void Write(string source,string output,double from,double length,double lead,string scratch){
            if(string.IsNullOrEmpty(source) || !File.Exists(source))throw new FileNotFoundException("该难度缺少本地音轨。");
            bool archive=Path.GetExtension(source).Equals(".2dx",StringComparison.OrdinalIgnoreCase);
            string input=Path.Combine(scratch,archive?"input.wav":"input"+(Path.GetExtension(source).Equals(".s3v",StringComparison.OrdinalIgnoreCase)?".wma":Path.GetExtension(source)));
            if(archive)SongAudio.ReadWave(source,input);else File.Copy(source,input);
            string pcm=Path.Combine(scratch,"section.wav"),compressed=Path.Combine(scratch,"section-adpcm.wav");
            using(var decoded=new MediaFoundationReader(input))
            using(var resampled=new MediaFoundationResampler(decoded,new WaveFormat(44100,16,2))){
                if(from>=decoded.TotalTime.TotalSeconds)throw new InvalidDataException("片段起点超出音轨长度。");
                var clip=new OffsetSampleProvider(resampled.ToSampleProvider()){
                    SkipOver=TimeSpan.FromSeconds(from),Take=TimeSpan.FromSeconds(length),
                    DelayBy=TimeSpan.FromSeconds(lead),LeadOut=TimeSpan.FromSeconds(.4)};
                var samples=new SampleToWaveProvider16(clip);
                // Some charts keep their final bars after the source music ends.
                // Match the chart's exact duration, including that silence.
                var format=samples.WaveFormat;byte[] buffer=new byte[32768];
                long remaining=(long)Math.Round((lead+length+.4)*format.SampleRate)*format.BlockAlign;
                using(var writer=new WaveFileWriter(pcm,format)){
                    bool ended=false;
                    while(remaining>0){
                        int size=(int)Math.Min(buffer.Length,remaining);
                        int read=ended?0:samples.Read(buffer,0,size);
                        if(read==0){ended=true;Array.Clear(buffer,0,size);read=size;}
                        writer.Write(buffer,0,read);remaining-=read;
                    }
                }
            }
            using(var raw=new WaveFileReader(pcm))
            using(var adpcm=new WaveFormatConversionStream(new AdpcmWaveFormat(44100,2),raw))
                WaveFileWriter.CreateWaveFile(compressed,adpcm);
            using(var wave=File.OpenRead(compressed))
            using(var file=File.Create(output))
            using(var writer=new BinaryWriter(file)){
                var name=new byte[16];Encoding.ASCII.GetBytes("studio_practice").CopyTo(name,0);
                writer.Write(name);writer.Write(76);writer.Write(1);writer.Write(new byte[48]);writer.Write(76);
                writer.Write(0x39584432);writer.Write(24);writer.Write(checked((int)wave.Length));
                writer.Write((short)0x3231);writer.Write((short)-1);writer.Write((short)64);writer.Write((short)1);writer.Write(0);
                wave.CopyTo(file);
            }
        }
    }
}
