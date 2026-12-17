using System;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;

namespace Undertow.Boss
{
    internal static class K99BWave
    {
        internal static ConfigEntry<bool> Automatic;
        internal static void Bind(ConfigFile config)
        {
            Automatic=config.Bind("K99B","AutomaticCurtain",true,"Host enables automatic acoustic pulse. Manual activation remains available.");
        }
        internal static string FileName(string dir,string name)
        {
            return Path.Combine(dir,"audio","k99b",name+".wav");
        }

        internal static float[] Decode(byte[] data,out int rate)
        {
            rate=0;
            using(var r=new BinaryReader(new MemoryStream(data)))
            {
                var s=r.BaseStream;
                if(s.Length<44 || r.ReadUInt32()!=0x46464952 || r.ReadUInt32()!=s.Length-8 || r.ReadUInt32()!=0x45564157)
                    throw new InvalidDataException("RIFF/WAVE");
                int start=0,size=0,channels=0;
                while(s.Position+8<=s.Length)
                {
                    uint tag=r.ReadUInt32();
                    int count=r.ReadInt32();
                    long end=s.Position+count;
                    if(count<0 || end>s.Length) throw new InvalidDataException("chunk");
                    if(tag==0x20746d66)
                    {
                        if(count<16 || r.ReadUInt16()!=1) throw new InvalidDataException("PCM");
                        channels=r.ReadUInt16(); rate=r.ReadInt32();
                        if(channels<1 || channels>2 || rate<8000 || rate>96000 || r.ReadInt32()!=rate*channels*2 ||
                            r.ReadUInt16()!=channels*2 || r.ReadUInt16()!=16) throw new InvalidDataException("PCM16");
                    }
                    if(tag==0x61746164) { start=(int)s.Position; size=count; }
                    s.Position=end+(count&1);
                }
                if(channels==0 || size<=0 || size%(channels*2)!=0) throw new InvalidDataException("frames");
                var samples=new float[size/(channels*2)];
                s.Position=start;
                for(int i=0;i<samples.Length;i++)
                {
                    int sample=r.ReadInt16();
                    if(channels==2) sample+=r.ReadInt16();
                    samples[i]=sample/(32768f*channels);
                }
                return samples;
            }
        }
        internal static AudioClip Load(string name)
        {
            var file=FileName(Path.GetDirectoryName(typeof(K99BWave).Assembly.Location),name);
            try
            {
                if(!File.Exists(file) || new FileInfo(file).Length>8000000) throw new InvalidDataException("missing or oversized WAV");
                int rate;
                var data=Decode(File.ReadAllBytes(file),out rate);
                if(name=="railgun_charge_8s" && data.Length!=8*rate) throw new InvalidDataException("charge duration");
                var clip=AudioClip.Create(name,data.Length,1,rate,false);
                if(clip.SetData(data,0)) return clip;
                UnityEngine.Object.Destroy(clip);
                throw new InvalidDataException("SetData failed");
            }
            catch(Exception ex) { UndertowPlugin.Log.LogWarning(file+" "+ex.Message); }
            return null;
        }
    }
}
