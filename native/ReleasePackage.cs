using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

[assembly:TargetFramework(".NETFramework,Version=v4.8")]
namespace TorchBuild {
internal sealed class ReleasePackage {
    const string Releases="https://github.com/AsuraMI233/TorchBuild/releases";
    internal const string Repository=Releases+"/latest";
    internal const string Api="https://api.github.com/repos/AsuraMI233/TorchBuild/releases";
    internal const long ZipLimit=128L*1024*1024, ExtractLimit=256L*1024*1024;
    internal const string Dll="tli_talent_budget_v1.dll";
    internal readonly Version Version;
    internal readonly long Size, Id;
    internal readonly string Digest;

    internal ReleasePackage(Version version,long size,string digest,long id=0){
        if(version==null||version.Build<0||version.Revision!=-1||size<1||size>ZipLimit||
            !Regex.IsMatch(digest??"",@"\A[0-9a-f]{64}\z",RegexOptions.CultureInvariant))
            throw new InvalidDataException("Недопустимый размер, номер или SHA-256 пакета.");
        Version=version;Size=size;Digest=digest;Id=id;
    }

    internal static Version ParseVersion(string value){
        Version version;
        if(!Regex.IsMatch(value??"",@"\A(0|[1-9][0-9]{0,9})\.(0|[1-9][0-9]{0,9})\.(0|[1-9][0-9]{0,9})\z")||
            !Version.TryParse(value,out version))throw new InvalidDataException("Ожидается номер выпуска X.Y.Z.");
        return version;
    }

    internal static string Executable(Version version){
        return "TorchBuild-"+version.ToString(version.Build==0?2:3)+".exe";
    }
    internal static string Archive(Version version){return "TorchBuild-"+version+"-win-x64.zip";}
    internal static string Hash(Stream stream){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
    }

    static object Field(IDictionary<string,object> record,string key){
        object value;
        return record.TryGetValue(key,out value)?value:null;
    }
    static long Number(object value){return value is int?(int)value:value is long?(long)value:0;}

    internal static ReleasePackage ReadLatest(string json,Version current){
        var root=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
        if(root==null||!Equals(Field(root,"draft"),false)||!Equals(Field(root,"prerelease"),false))
            throw new InvalidDataException("Ответ GitHub не содержит стабильный опубликованный выпуск.");
        var tag=Field(root,"tag_name") as string;
        var version=ParseVersion(tag!=null&&tag.StartsWith("v",StringComparison.Ordinal)?tag.Substring(1):null);
        if(version<=current)return null;
        var assets=Field(root,"assets") as System.Collections.IEnumerable;
        ReleasePackage package=null;
        if(assets!=null)foreach(var entry in assets){
            var asset=entry as IDictionary<string,object>;
            if(asset==null||!Equals(Field(asset,"name"),Archive(version)))continue;
            var digest=Field(asset,"digest") as string;
            var id=Number(Field(asset,"id"));
            if(package!=null||!Equals(Field(asset,"state"),"uploaded")||id<=0||digest==null||
                !digest.StartsWith("sha256:",StringComparison.Ordinal))
                throw new InvalidDataException("GitHub не подтвердил опубликованный ZIP и его SHA-256.");
            package=new ReleasePackage(version,Number(Field(asset,"size")),digest.Substring(7),id);
        }
        if(package==null)throw new InvalidDataException("В выпуске GitHub отсутствует "+Archive(version)+".");
        return package;
    }

    internal static bool DownloadHost(Uri uri){
        return uri!=null&&uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.IsDefaultPort&&
            uri.UserInfo.Length==0&&uri.Fragment.Length==0&&
            (uri.Host=="api.github.com"||uri.Host=="github.com"||uri.Host=="release-assets.githubusercontent.com");
    }

    static HttpClient Client(){
        var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
        http.DefaultRequestHeaders.UserAgent.ParseAdd("TorchBuild-Windows");
        return http;
    }
    internal static async Task<ReleasePackage> Latest(Version current){
        using(var http=Client())
        using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25)))
        using(var request=new HttpRequestMessage(HttpMethod.Get,Api+"/latest")){
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false))
            using(timeout.Token.Register(response.Dispose))
            using(var json=new MemoryStream()){
                response.EnsureSuccessStatusCode();
                using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    await Transfer(input,json,2*1024*1024,timeout.Token).ConfigureAwait(false);
                return ReadLatest(new UTF8Encoding(false,true).GetString(json.ToArray()),current);
            }
        }
    }

    internal async Task Download(string file){
        var uri=new Uri(Releases+"/download/v"+Version+"/"+Archive(Version));
        using(var http=Client())
        using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(10))){
            for(int hop=0;hop<=4;hop++){
                if(!DownloadHost(uri))throw new InvalidDataException("GitHub направил загрузку на недоверенный адрес.");
                using(var request=new HttpRequestMessage(HttpMethod.Get,uri)){
                    request.Headers.Accept.ParseAdd("application/octet-stream");
                    using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false))
                    using(timeout.Token.Register(response.Dispose)){
                        int status=(int)response.StatusCode;
                        if(status==301||status==302||status==303||status==307||status==308){
                            if(response.Headers.Location==null)break;
                            uri=new Uri(uri,response.Headers.Location);
                            continue;
                        }
                        response.EnsureSuccessStatusCode();
                        long? length=response.Content.Headers.ContentLength;
                        if(length.HasValue&&length.Value!=Size)throw new InvalidDataException("Размер ответа отличается от размера GitHub.");
                        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,true))
                        using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false)){
                            await Transfer(input,output,Size,timeout.Token).ConfigureAwait(false);
                            Verify(output);
                        }
                        return;
                    }
                }
            }
        }
        throw new InvalidDataException("Превышено число переходов при загрузке.");
    }

    internal static async Task Transfer(Stream input,Stream output,long limit,CancellationToken cancel){
        var buffer=new byte[65536];
        long total=0;
        int count;
        while((count=await input.ReadAsync(buffer,0,buffer.Length,cancel).ConfigureAwait(false))!=0){
            total+=count;
            if(total>limit)throw new InvalidDataException("Превышен допустимый размер данных.");
            await output.WriteAsync(buffer,0,count,cancel).ConfigureAwait(false);
        }
    }

    internal void Verify(Stream zip){
        zip.Position=0;
        if(zip.Length!=Size||Hash(zip)!=Digest)throw new InvalidDataException("Не совпал размер или SHA-256 ZIP.");
        zip.Position=0;
    }

    internal void Extract(Stream zip,string folder){
        Verify(zip);
        var expected=new HashSet<string>(Files(Version),StringComparer.Ordinal);
        using(var archive=new ZipArchive(zip,ZipArchiveMode.Read,true)){
            if(archive.Entries.Count!=expected.Count)throw new InvalidDataException("В ZIP должно быть ровно четыре файла.");
            long total=0;
            foreach(var entry in archive.Entries){
                if(!expected.Remove(entry.FullName)||entry.Length<=0||entry.Length>ExtractLimit-total)
                    throw new InvalidDataException("Недопустимые путь, повтор или размер файла в ZIP.");
                total+=entry.Length;
            }
            Directory.CreateDirectory(Path.Combine(folder,"data"));
            foreach(var entry in archive.Entries){
                var name=Path.Combine(folder,entry.FullName.Replace('/','\\'));
                using(var input=entry.Open())
                using(var output=new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    Transfer(input,output,entry.Length,CancellationToken.None).GetAwaiter().GetResult();
                    if(output.Length!=entry.Length)throw new InvalidDataException("Файл ZIP обрезан.");
                }
            }
        }
        var meta=FileVersionInfo.GetVersionInfo(Path.Combine(folder,Executable(Version)));
        if(meta.FileMajorPart!=Version.Major||meta.FileMinorPart!=Version.Minor||meta.FileBuildPart!=Version.Build||meta.FilePrivatePart!=0)
            throw new InvalidDataException("FileVersion приложения не совпадает с версией выпуска.");
    }

    internal static string[] Files(Version version){
        return new[]{Executable(version),Dll,"data/heroes.sqlite","data/patches.sqlite"};
    }
}
}
