using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace TorchBuild {

// LZ-String encodedURIComponent wire format (MIT): https://github.com/pieroxy/lz-string
static class PublicGuideCompression {
    internal const int InputLimit=1000000, OutputLimit=6000000;
    const int DictionaryLimit=262144;
    const string Alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+-";

    struct Phrase {
        public int Prefix,Length;
        public char First,Last;
    }

    sealed class BitReader {
        readonly string source;
        int offset,bits,word;
        internal BitReader(string source){this.source=source;}
        internal int Read(int width){
            int value=0;
            for(int i=0;i<width;i++){
                if(bits==0){
                    if(offset==source.Length)throw Invalid();
                    word=Alphabet.IndexOf(source[offset++]);
                    if(word<0)throw Invalid();
                    bits=6;
                }
                value|=((word>>--bits)&1)<<i;
            }
            return value;
        }
        internal void End(){
            if(bits==0&&source.Length-offset!=1||bits!=0&&offset!=source.Length)throw Invalid();
            if(Read(bits==0?6:bits)!=0)throw Invalid();
        }
    }

    internal static string Decode(string encoded,CancellationToken cancel,int outputLimit=OutputLimit){
        if(string.IsNullOrEmpty(encoded)||encoded.Length>InputLimit)throw Invalid();
        var reader=new BitReader(encoded);
        int start=reader.Read(2);
        if(start==2){reader.End();return "";}
        if(start>1)throw Invalid();
        char initial=(char)reader.Read(start==0?8:16);
        var dictionary=new List<Phrase>{default(Phrase),default(Phrase),default(Phrase),Literal(initial)};
        var output=new char[Math.Min(outputLimit,4096)];
        if(output.Length==0)throw Invalid();
        output[0]=initial;
        int length=1,previous=3,width=3,remaining=4;
        while(true){
            cancel.ThrowIfCancellationRequested();
            int code=reader.Read(width);
            if(code==2){reader.End();return new string(output,0,length);}
            if(code<2){
                char letter=(char)reader.Read(code==0?8:16);
                code=dictionary.Count;
                Add(dictionary,Literal(letter));
                Advance(ref width,ref remaining);
            }
            if(code>dictionary.Count)throw Invalid();
            var prior=dictionary[previous];
            bool forward=code==dictionary.Count;
            var phrase=forward?Extend(previous,prior,prior.First):dictionary[code];
            if(phrase.Length>outputLimit-length)throw Invalid();
            int end=length+phrase.Length;
            char first=phrase.First;
            if(end>output.Length)Array.Resize(ref output,Math.Min(outputLimit,Math.Max(end,output.Length*2)));
            for(int at=end-1;at>=length;at--){
                output[at]=phrase.Last;
                if(at>length)phrase=dictionary[phrase.Prefix];
            }
            length=end;
            Add(dictionary,Extend(previous,prior,first));
            Advance(ref width,ref remaining);
            previous=code;
        }
    }

    static Phrase Literal(char c){return new Phrase{Prefix=-1,Length=1,First=c,Last=c};}
    static Phrase Extend(int code,Phrase phrase,char c){
        return new Phrase{Prefix=code,Length=phrase.Length+1,First=phrase.First,Last=c};
    }
    static void Add(List<Phrase> dictionary,Phrase phrase){
        if(dictionary.Count>=DictionaryLimit)throw Invalid();
        dictionary.Add(phrase);
    }
    static void Advance(ref int width,ref int remaining){
        if(--remaining==0){remaining=1<<width;width++;}
    }
    static InvalidDataException Invalid(){return new InvalidDataException("Сжатые данные гайда повреждены или превышают предел формата.");}
}
}
