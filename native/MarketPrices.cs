using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace TorchBuild {
static class MarketPrices {
    const string Api=UniqueCatalog.Host+"/api/public/v1/";
    public const string Unknown="Цена неизвестна.";
#pragma warning disable 0649 // Public JSON contract.
    sealed class Prices {
        public string sourceUrl,attribution,currency;
        public int count;
        public Price[] items;
    }
    sealed class Price {
        public int id,players7d;
        public decimal? price;
        public string updatedAt;
    }
    sealed class Leagues { public string @default;public League[] leagues; }
    sealed class League { public string id,name; }
#pragma warning restore 0649

    public static async Task<string> Get(int id){
        try{
            using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(12))){
                var replies=await Task.WhenAll(CompanionHttp.Get(Api+"prices",null,2*1024*1024,limit.Token),
                    CompanionHttp.Get(Api+"leagues",null,65536,limit.Token));
                if(replies.Any(reply=>reply.Status!=200))return Unknown+" Публичный источник временно недоступен.";
                return Describe(id,replies[0].Body,replies[1].Body,DateTimeOffset.UtcNow);
            }
        }catch(Exception error){
            if(!(error is IOException||error is InvalidDataException||error is InvalidOperationException||error is FormatException||
                error is ArgumentException||error is OverflowException||error is HttpRequestException||error is OperationCanceledException))throw;
            return Unknown+" Не удалось проверить открытые данные.";
        }
    }

    internal static string Describe(int id,string body,string leaguesJson,DateTimeOffset now){
        var feed=Storage.Json.Deserialize<Prices>(body);
        var leagues=Storage.Json.Deserialize<Leagues>(leaguesJson);
        if(feed==null||feed.currency!="FE"||feed.sourceUrl!=UniqueCatalog.Host||!Rules.Text(feed.attribution,120)||
            feed.items==null||feed.items.Length!=feed.count||leagues==null||leagues.leagues==null||string.IsNullOrEmpty(leagues.@default))
            return Unknown;
        var matches=feed.items.Where(row=>row!=null&&row.id==id).Take(2).ToArray();
        var current=leagues.leagues.Where(row=>row!=null&&row.id==leagues.@default).Take(2).ToArray();
        if(matches.Length!=1||current.Length!=1)return Unknown;
        var quote=matches[0];
        DateTimeOffset updated;
        if(quote.price<=0||!quote.price.HasValue||quote.players7d<3||quote.updatedAt==null||
            !DateTimeOffset.TryParse(quote.updatedAt,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out updated)||
            updated>now)return Unknown;
        if(now-updated>TimeSpan.FromHours(24))return Unknown+" Последнее наблюдение устарело · "+Stamp(updated)+".";
        return "Медиана сообщества: "+quote.price.Value.ToString("0.####",CultureInfo.GetCultureInfo("ru-RU"))+
            " FE · "+(current[0].name??current[0].id)+" ("+current[0].id+") · "+quote.players7d+
            " игроков за 7 дней · "+Stamp(updated)+" · "+feed.attribution;
    }

    static string Stamp(DateTimeOffset date){return date.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'",CultureInfo.InvariantCulture);}
}
}
