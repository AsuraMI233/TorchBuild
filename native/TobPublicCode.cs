using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace TorchBuild {
static class TobPublicCode {
    public const int MaxCode=262144;
    const int MaxJson=16*1024*1024;
    const string Alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
    static readonly string[] BuildFields={"skills","items","inventory","equipped","traits","hero","talents",
        "pactspirits","slates","hero_memories","config","character_level","follower","loadouts"};

    // Throttle reads so DeflateStream cannot buffer unconsumed bytes past the final block.
    sealed class ExactInput : MemoryStream {
        internal bool EndRequested;
        internal ExactInput(byte[] bytes,int count):base(bytes,6,count,false){}
        public override int Read(byte[] buffer,int offset,int count){
            int size=base.Read(buffer,offset,Math.Min(1,count));
            if(size==0&&count!=0)EndRequested=true;
            return size;
        }
    }

    internal static string Read(string code,out string[] sections){
        if(code==null||code.Length>MaxCode||!code.StartsWith("TOB1:",StringComparison.Ordinal))
            throw new InvalidDataException("Некорректный заголовок TOB1.");
        string payload=code.Substring(5);
        if(payload.Length%4==1||payload.Any(c=>Alphabet.IndexOf(c)<0))
            throw new InvalidDataException("Некорректный base64url TOB1.");
        var bytes=Convert.FromBase64String(payload.Replace('-','+').Replace('_','/')+new string('=',(4-payload.Length%4)%4));
        if(bytes.Length<11||Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_')!=payload)
            throw new InvalidDataException("Некорректная упаковка TOB1.");
        uint length=UInt32At(bytes,0);
        if(length==0||length>MaxJson||(bytes[4]&15)!=8||bytes[4]>>4>7||(bytes[5]&32)!=0||
            ((bytes[4]<<8)+bytes[5])%31!=0)
            throw new InvalidDataException("Недопустимый размер или заголовок zlib TOB1.");
        var json=new byte[(int)length];
        using(var input=new ExactInput(bytes,bytes.Length-10))
        using(var inflate=new DeflateStream(input,CompressionMode.Decompress)){
            int offset=0;
            while(offset<json.Length){
                int count=inflate.Read(json,offset,json.Length-offset);
                if(count==0)break;
                offset+=count;
            }
            if(offset!=json.Length||inflate.ReadByte()!=-1||input.EndRequested||input.Position!=input.Length||
                Adler32(json)!=UInt32At(bytes,bytes.Length-4))
                throw new InvalidDataException("Размер, граница потока или контрольная сумма TOB1 не совпали.");
        }
        var reader=new JavaScriptSerializer{MaxJsonLength=MaxJson,RecursionLimit=48};
        var build=reader.DeserializeObject(new UTF8Encoding(false,true).GetString(json)) as Dictionary<string,object>;
        if(build==null)throw new InvalidDataException("TOB1 не содержит объект билда.");
        sections=BuildFields.Where(build.ContainsKey).ToArray();
        if(sections.Length==0)throw new InvalidDataException("TOB1 не содержит полей билда.");
        var evidence=sections.ToDictionary(key=>key,key=>build[key]);
        return Storage.ContentHash(Encoding.UTF8.GetBytes(reader.Serialize(DamageScenario.Canonical(evidence))));
    }

    static uint UInt32At(byte[] bytes,int start){
        return (uint)bytes[start]<<24|(uint)bytes[start+1]<<16|(uint)bytes[start+2]<<8|bytes[start+3];
    }

    static uint Adler32(byte[] bytes){
        uint a=1,b=0;
        foreach(byte value in bytes){a=(a+value)%65521;b=(b+a)%65521;}
        return b<<16|a;
    }
}
}
