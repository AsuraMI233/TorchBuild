using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TorchBuild {
sealed class CompanionReply {
    public int Status;
    public string Body,ETag,MediaType;
    public DateTimeOffset? RetryAt;
}

static class CompanionHttp {
    static readonly Lazy<HttpClient> Client=new Lazy<HttpClient>(()=>new HttpClient(new HttpClientHandler{
        AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,
        AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
    }));

    internal static async Task<CompanionReply> Get(string url,string etag,int maxBytes,CancellationToken cancellation){
        using(var query=new HttpRequestMessage(HttpMethod.Get,url)){
            EntityTagHeaderValue tag;
            if(EntityTagHeaderValue.TryParse(etag,out tag))query.Headers.IfNoneMatch.Add(tag);
            using(var response=await Client.Value.SendAsync(query,HttpCompletionOption.ResponseHeadersRead,cancellation).ConfigureAwait(false)){
                var delay=response.Headers.RetryAfter;
                var result=new CompanionReply{Status=(int)response.StatusCode,
                    MediaType=response.Content.Headers.ContentType==null?null:response.Content.Headers.ContentType.MediaType,
                    ETag=response.Headers.ETag==null?null:response.Headers.ETag.ToString(),
                    RetryAt=delay==null?null:delay.Date??(delay.Delta.HasValue?(DateTimeOffset?)DateTimeOffset.UtcNow.Add(delay.Delta.Value):null)};
                if(result.Status!=200)return result;
                if(response.Content.Headers.ContentLength>maxBytes)throw new InvalidDataException("Ответ TLI Companion слишком велик.");
                using(cancellation.Register(response.Dispose))
                using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var body=new MemoryStream()){
                    var buffer=new byte[32768];
                    for(int size;(size=await stream.ReadAsync(buffer,0,buffer.Length,cancellation).ConfigureAwait(false))>0;){
                        if(body.Length+size>maxBytes)throw new InvalidDataException("Ответ TLI Companion слишком велик.");
                        body.Write(buffer,0,size);
                    }
                    result.Body=new UTF8Encoding(false,true).GetString(body.ToArray());
                }
                return result;
            }
        }
    }
}
}
