using LyricOverlay.Lyrics;
using LyricOverlay.Services;
using System.Text.Json;
using System.Text;
using System.Net.Http;

// Optional plain LRC source. Do not accept a different artist or edit.
static class Fallback {
 static readonly HttpClient http=new(){Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=2000000};
 static bool Same(PlaybackSnapshot track,string title,string artist)=>
 TrackMatch.IsRemix(track.Title)||TrackMatch.IsRemix(title)
 ?TrackMatch.Key(title)==TrackMatch.Key(track.Title)&&TrackMatch.Key(artist)==TrackMatch.Key(track.Artist)
 :TrackMatch.SameTitle(title,track.Title)&&TrackMatch.SameArtist(artist,track.Artist)&&TrackMatch.Penalty(track.Title,title)<3;
 public static async Task<LyricsResult?> Find(PlaybackSnapshot track){
 try{
 if(track.Duration.TotalSeconds<5||track.Duration.TotalHours>1)return null;
 string query=Uri.EscapeDataString(TrackMatch.LeadArtist(track.Artist)+" - "+TrackMatch.BaseTitle(track.Title));
 var json=await http.GetStringAsync($"https://lyrics.kugou.com/search?ver=1&man=yes&client=pc&keyword={query}&duration={(int)track.Duration.TotalMilliseconds}");
 using var response=JsonDocument.Parse(json);
 var match=response.RootElement.GetProperty("candidates").EnumerateArray()
 .Where(x=>Same(track,x.GetProperty("song").GetString()??"",x.GetProperty("singer").GetString()??""))
 .Select(x=>new{item=x,error=Math.Abs(double.Parse(x.GetProperty("duration").ToString())-track.Duration.TotalMilliseconds)})
 .Where(x=>x.error<=2500).OrderBy(x=>x.error).FirstOrDefault();
 if(match==null)return null;
 string id=Uri.EscapeDataString(match.item.GetProperty("id").ToString());
 string key=Uri.EscapeDataString(match.item.GetProperty("accesskey").ToString());
 using var lyric=JsonDocument.Parse(await http.GetStringAsync($"https://lyrics.kugou.com/download?ver=1&client=pc&id={id}&accesskey={key}&fmt=lrc&charset=utf8"));
 string raw=Encoding.UTF8.GetString(lyric.RootElement.GetProperty("content").GetBytesFromBase64());
 var doc=LrcDocument.Parse(raw);
 return doc!=null?new LyricsResult(LyricsState.Synced,doc,"KuGou"):null;
 }catch(Exception e){LyricOverlay.Diagnostics.Log.Error("KuGou",e);return null;}
 }
}
