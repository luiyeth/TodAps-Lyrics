using LyricOverlay.Lyrics;
using LyricOverlay.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;
using System.Reflection;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace LyricOverlay.Diagnostics {
 static class Log {
 public static void Error(string msg,Exception e)=>System.Diagnostics.Debug.WriteLine(msg+e.Message);
 public static void Info(string msg)=>System.Diagnostics.Debug.WriteLine(msg);
 }
}
namespace LyricOverlay.Lyrics {
 public enum LyricsState {Synced,Instrumental,NotFound,Error}
 public sealed record LyricsResult(LyricsState State,LrcDocument? Document,string? Message,IReadOnlyList<IReadOnlyList<TimedWord>>? WordTimings=null);
}
namespace LyricOverlay.Services {
 public sealed record PlaybackSnapshot(string Title,string Artist,string Album,TimeSpan Position,TimeSpan Duration,bool IsPlaying,string SourceApp);
}
class Player:Form {
 readonly WebView2 web=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(10,7,24)};
 readonly System.Windows.Forms.Timer clock=new(){Interval=560};
 readonly PlaybackMeter meter=new();
 readonly System.Windows.Forms.Timer meterClock=new(){Interval=30};
 bool meterPlaying,spotifyMeter;
 readonly LrclibProvider provider=new();
 Manager? manager;
 Session? active;
 string mode="spotify",key="";
 bool busy,compact,full,ready,extra;
 string prefs="[]";
 Rectangle saved;
 FormWindowState state;
 int generation,coverAttempts;bool hasArt,fetching;
 long retryCover;
 readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TodapsMusicLyrics");
 readonly bool test;
 static string Resource(string name){using var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("TodapsMusic."+name)!);return r.ReadToEnd();}
 [STAThread] static void Main(string[] args){
 ApplicationConfiguration.Initialize();
 bool verify=args.Contains("--test");
 using var instance=new Mutex(false,@"Local\TodAps.Lyrics.Desktop",out var first);
 if(!verify&&!first){
  using var self=System.Diagnostics.Process.GetCurrentProcess();
  foreach(var app in System.Diagnostics.Process.GetProcessesByName(self.ProcessName)){
   if(app.Id==self.Id||app.SessionId!=self.SessionId||app.MainWindowHandle==IntPtr.Zero)continue;
   var handle=app.MainWindowHandle;
   if(IsIconic(handle))ShowWindowAsync(handle,9);
   SetForegroundWindow(handle);break;
  }
  return;
 }
 Application.Run(new Player(verify));
 }
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr handle,int command);
 Player(bool verify){
 test=verify;Text="TodAps Lyrics";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
 BackColor=Color.FromArgb(10,7,24);StartPosition=FormStartPosition.CenterScreen;
 MinimumSize=new Size(520,350);Size=new Size(Math.Min(1180,Screen.PrimaryScreen!.WorkingArea.Width),Math.Min(755,Screen.PrimaryScreen.WorkingArea.Height));
 Controls.Add(web);clock.Tick+=async(_,_)=>await Poll();
 meterClock.Tick+=(_,_)=>{
 if(!ready||!meterPlaying||compact||WindowState==FormWindowState.Minimized||mode=="local")return;
 Send(new{peak=Math.Round(meter.Peak(spotifyMeter),4)});
 };
 FormClosed+=(_,_)=>{ready=false;generation++;clock.Dispose();meterClock.Dispose();meter.Dispose();};
 Shown+=async(_,_)=>{
 try{
 Directory.CreateDirectory(folder);
 var path=Path.Combine(folder,test?"test.json":"look.json");
 try{
 var values=JsonSerializer.Deserialize<int[]>(File.ReadAllText(path))??[];
 prefs=JsonSerializer.Serialize(values);
 extra=values.Length>9&&values[9]==1;
 }catch{}
 FormClosing+=(_,_)=>{try{
 if(!test&&ready){File.WriteAllText(path+".tmp",prefs);File.Move(path+".tmp",path,true);}
 }catch{}};
 var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"WebView"));
 await web.EnsureCoreWebView2Async(env);
 var core=web.CoreWebView2;
 core.Settings.AreDefaultContextMenusEnabled=false;
 core.Settings.AreDevToolsEnabled=false;core.Settings.IsStatusBarEnabled=false;
 core.Settings.IsZoomControlEnabled=false;core.Settings.IsSwipeNavigationEnabled=false;
 core.NavigationStarting+=(_,e)=>{if(ready)e.Cancel=true;};
 core.NewWindowRequested+=(_,e)=>e.Handled=true;
 core.WebMessageReceived+=async(_,e)=>{try{await Command(e.TryGetWebMessageAsString());}catch{Send(new{error="El reproductor no admite esa acción"});}};
 core.NavigationCompleted+=async(_,e)=>{
 ready=true;meterClock.Start();
 if(test){await Verify();return;}
 clock.Start();await Poll();
 };
 web.NavigateToString(Resource("TodapsMusic.html").Replace("%%PREFS%%",prefs).Replace("%%MIT%%",System.Net.WebUtility.HtmlEncode(Resource("LICENSE-LyricsOverlay.txt")+"\n\nNAudio · WASAPI\n"+Resource("LICENSE-NAudio.txt"))));
 }catch(WebView2RuntimeNotFoundException){
 MessageBox.Show("Falta Microsoft Edge WebView2. Vuelve a ejecutar el instalador de TodAps Lyrics con conexión a internet para instalarlo.","TodAps Lyrics",MessageBoxButtons.OK,MessageBoxIcon.Information);Close();
 }catch(Exception e){if(!IsDisposed){MessageBox.Show("No se pudo abrir TodAps Lyrics. "+e.Message,"TodAps Lyrics");Close();}}
 };
 }
 void Send(object data){if(!IsDisposed&&ready)web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(data));}
 static bool Spotify(string id)=>id.Contains("spotify",StringComparison.OrdinalIgnoreCase);
 static bool Playing(Session s)=>s.GetPlaybackInfo()?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
 async Task Poll(){
 if(!ready||busy||mode=="local")return;
 busy=true;
 try{
 int v=generation;
 manager??=await Manager.RequestAsync();
 var current=manager.GetCurrentSession();
 var list=manager.GetSessions().Where(x=>!x.SourceAppUserModelId.Contains("TodapsMusic",StringComparison.OrdinalIgnoreCase)&&!x.SourceAppUserModelId.Contains("TodapsLyrics",StringComparison.OrdinalIgnoreCase));
 var s=mode=="auto"?list.OrderByDescending(x=>Playing(x)).ThenByDescending(x=>Spotify(x.SourceAppUserModelId)).ThenByDescending(x=>x.SourceAppUserModelId==current?.SourceAppUserModelId).FirstOrDefault():list.FirstOrDefault(x=>Spotify(x.SourceAppUserModelId));
 var m=s==null?null:await s.TryGetMediaPropertiesAsync();
 if(v!=generation||IsDisposed)return;
 if(s==null||m==null||string.IsNullOrWhiteSpace(m.Title)){
 if(key!=""){key="";generation++;}
 meterPlaying=false;active=null;Send(new{waiting=true});return;
 }
 active=s;
 var info=s.GetPlaybackInfo();var tl=s.GetTimelineProperties();
 var dur=tl.EndTime>tl.StartTime?tl.EndTime:tl.MaxSeekTime;
 var pos=tl.Position;bool playing=Playing(s);
 meterPlaying=playing;spotifyMeter=Spotify(s.SourceAppUserModelId);
 var drift=DateTimeOffset.Now-tl.LastUpdatedTime;
 if(playing&&drift.TotalSeconds>=0&&drift.TotalSeconds<Math.Max(30,dur.TotalSeconds+5))pos+=drift*(info?.PlaybackRate??1);
 var snap=new PlaybackSnapshot(m.Title.Trim(),m.Artist.Trim(),m.AlbumTitle.Trim(),pos,dur,playing,s.SourceAppUserModelId);
 var next=string.Join("\u241f",snap.SourceApp,snap.Artist,snap.Title,snap.Album,dur.TotalSeconds>1);
 bool changed=next!=key;
 if(changed){key=next;generation++;}
 Send(new{track=true,changed,title=snap.Title,artist=snap.Artist,playing,position=Math.Max(0,pos.TotalSeconds),duration=Math.Max(0,dur.TotalSeconds),source=Spotify(snap.SourceApp)?"Spotify":Path.GetFileNameWithoutExtension(snap.SourceApp),rate=info?.PlaybackRate??1});
 if(changed){coverAttempts=0;hasArt=false;fetching=false;retryCover=0;_=Lookup(snap,generation);}
 if(!hasArt&&!fetching&&coverAttempts<6&&Environment.TickCount64>=retryCover&&m.Thumbnail!=null){
 fetching=true;coverAttempts++;retryCover=Environment.TickCount64+2000*coverAttempts;
 _=Cover(m.Thumbnail,generation,snap);
 }
 }catch{manager=null;active=null;key="";generation++;Send(new{waiting=true,error="No se pudo leer la sesión de Windows"});}
 finally{busy=false;}
 }
 
// Only request a better copy of the artwork reported by Windows for the current track.
static readonly System.Net.Http.HttpClient artHttp=new(){Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=14_000_000};
static string Canon(string value)=>System.Text.RegularExpressions.Regex.Replace(value.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD),@"[^\p{L}\p{N}]","");
static string Field(JsonElement e,string k)=>e.TryGetProperty(k,out var f)?f.ToString():"";
async Task Upgrade(PlaybackSnapshot song,int v){
 try{
 if(!Spotify(song.SourceApp)||song.Artist.Length==0||song.Title.Length==0||song.Duration.TotalSeconds>1200)return;
 await Task.Delay(600);if(v!=generation||IsDisposed)return;
 string name=song.Artist.Split(new[]{", ","; "," & "," feat. "},StringSplitOptions.None)[0];
 string query=Uri.EscapeDataString(name+" "+song.Title);
 foreach(string region in new[]{"mx","us"}){
 if(v!=generation||IsDisposed)return;
 using var doc=JsonDocument.Parse(await artHttp.GetStringAsync($"https://itunes.apple.com/search?term={query}&entity=song&country={region}&limit=12"));
 var results=doc.RootElement.GetProperty("results").EnumerateArray()
 .Where(r=>Canon(Field(r,"artistName")).Contains(Canon(name))&&Canon(Field(r,"trackName"))==Canon(song.Title))
 .Where(r=>song.Duration.TotalSeconds<2||!r.TryGetProperty("trackTimeMillis",out var m)||Math.Abs(m.GetDouble()/1000-song.Duration.TotalSeconds)<5)
 .OrderByDescending(r=>Canon(Field(r,"collectionName"))==Canon(song.Album))
 .Select(r=>Field(r,"artworkUrl100")).Distinct().Take(2);
 foreach(var link in results){
 if(!Uri.TryCreate(link,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!uri.Host.EndsWith(".mzstatic.com",StringComparison.OrdinalIgnoreCase)||!link.Contains("100x100bb"))continue;
 foreach(var size in new[]{3000,1600}){
 if(v!=generation||IsDisposed)return;
 try{
 var data=await artHttp.GetByteArrayAsync(link.Replace("100x100bb",$"{size}x{size}bb"));
 if(v!=generation||IsDisposed)return;
 if(data.Length>5000){Send(new{upgrade=Convert.ToBase64String(data)});break;}
 }catch(System.Net.Http.HttpRequestException){}
 }
 }
 if(results.Any())return;
 }
 }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
}
 async Task Cover(Windows.Storage.Streams.IRandomAccessStreamReference thumb,int v,PlaybackSnapshot snap){
 try{using var stream=await thumb.OpenReadAsync();if(stream.Size>5000000||stream.Size==0)return;
 using var reader=new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
 uint n=await reader.LoadAsync((uint)stream.Size);byte[] b=new byte[n];reader.ReadBytes(b);
 if(v==generation&&n>0){Send(new{cover=Convert.ToBase64String(b)});hasArt=true;_=Upgrade(snap,v);}}catch{}finally{if(v==generation)fetching=false;}
 }
 static object[] Rows(LyricsResult r,TimeSpan duration){
 var l=r.Document!.Lines;
 return l.Select((line,i)=>{
 var words=r.WordTimings!=null&&r.WordTimings.Count>i?r.WordTimings[i]:WordTiming.Build(line,i+1<l.Count?l[i+1].Time:duration);
 return (object)new object[]{line.Time.TotalSeconds,System.Text.RegularExpressions.Regex.Replace(line.Text,@"<\d+:[\d.:]+>",""),words.Select(w=>new object[]{w.Text,w.StartMs/1000,w.EndMs/1000,w.Glued})};
 }).ToArray();
 }
 async Task Lookup(PlaybackSnapshot snap,int v){
 try{
 if(snap.Artist.Length==0){Send(new{status="Sin artista · Abre un LRC"});return;}
 var r=await provider.GetAsync(snap);
 if(v!=generation)return;
 if(r.State==LyricsState.NotFound&&!LrclibProvider.IsRemix(snap.Title)){
 var artist=snap.Artist.Split(new[]{", ","; "," & "," feat. "},StringSplitOptions.None)[0];
 var title=System.Text.RegularExpressions.Regex.Replace(snap.Title,@"(?i)\s+(\(feat\.|\[feat\.| - remaster).*","").Trim();
 if(artist!=snap.Artist||title!=snap.Title)r=await provider.GetAsync(snap with{Artist=artist,Title=title,Album=""});
 }
 if(v!=generation)return;
 if(extra&&(r.State is LyricsState.Error or LyricsState.NotFound))r=await Fallback.Find(snap)??r;
 if(v!=generation)return;
 if(r.Document!=null)Send(new{rows=Rows(r,snap.Duration),status=r.Message=="KuGou"?"KuGou":"LRCLIB"});
 else Send(new{status=r.State switch{LyricsState.Instrumental=>"Instrumental",LyricsState.Error=>"Sin conexión a LRCLIB",_=>"Sin letra · Abre un LRC"}});
 }catch{if(v==generation)Send(new{status="Letra no disponible"});}
 }
 async Task Command(string cmd){
 if(cmd.StartsWith("prefs:")){prefs=JsonSerializer.Serialize(JsonSerializer.Deserialize<int[]>(cmd[6..]));return;}
 if(cmd is "extra" or "basic"){extra=cmd=="extra";generation++;key="";await Poll();return;}
 if(cmd is "spotify" or "auto" or "local"){mode=cmd;generation++;key="";active=null;await Poll();return;}
 if(cmd=="launch"){
 try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("spotify:"){UseShellExecute=true});}
 catch{Send(new{error="Abre Spotify o elige Windows · Auto para usar el navegador."});}
 return;}
 if(cmd is "mini" or "full"){
 if(!compact&&!full){state=WindowState;WindowState=FormWindowState.Normal;saved=Bounds;}
 var area=Screen.FromControl(this);
 compact=cmd=="mini"&&!compact;full=cmd=="full"&&!full;
 MinimumSize=compact?new Size(350,100):new Size(520,350);
 FormBorderStyle=compact||full?FormBorderStyle.None:FormBorderStyle.Sizable;
 TopMost=compact;
 if(compact){var rect=area.WorkingArea;int w=Math.Min(810,rect.Width);Bounds=new Rectangle(rect.Left+(rect.Width-w)/2,rect.Bottom-161,w,137);}
 else if(full)Bounds=area.Bounds;
 else{Bounds=saved;WindowState=state;}
 Send(new{compact,full});return;
 }
 if(cmd=="missingArt"){hasArt=false;return;}
 if(cmd=="move"&&compact){ReleaseCapture();SendMessage(Handle,0xA1,2,0);return;}
 if(active==null)return;
 bool ok=cmd switch{
 "toggle"=>await active.TryTogglePlayPauseAsync(),
 "prev"=>await active.TrySkipPreviousAsync(),
 "next"=>await active.TrySkipNextAsync(),
 _=>cmd.StartsWith("seek:")&&double.TryParse(cmd[5..],System.Globalization.CultureInfo.InvariantCulture,out var sec)&&await active.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(sec).Ticks)
 };
 if(!ok)Send(new{error="Este reproductor no admite ese control"});await Poll();
 }
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ReleaseCapture();
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
 async Task Verify(){
 try{
 await Task.Delay(800);await Poll(); for(int j=0;j<6;j++){await Task.Delay(850);await Poll();}await Task.Delay(400);for(int retry=0;retry<8&&active!=null;retry++){if(await web.ExecuteScriptAsync("Boolean(document.querySelector('#art img')?.naturalWidth>800)")=="true")break;await Task.Delay(1000);}generation++;
 var report=new List<string>{"SMTC="+(manager!=null),"Spotify="+(active!=null),"Meter="+meter.Matches+" peak="+meter.Maximum,"Art="+hasArt+" / "+coverAttempts};
 report.Add(await web.ExecuteScriptAsync("[document.title,document.getElementById('song').textContent,lines.length,idx,ln.children.length,time(),window.err,document.getElementById('credit').textContent]"));await Command("full");await Task.Delay(1100);report.Add(await web.ExecuteScriptAsync("[initialWidth,document.querySelector('#art img')?.naturalWidth,window.err]"));using(var live=File.Create("live.png"))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,live);await Command("full");await Task.Delay(300);var snap=new PlaybackSnapshot("Yellow","Coldplay","Parachutes",TimeSpan.FromSeconds(40),TimeSpan.FromSeconds(267),true,"Prueba");
 var remixTask=provider.GetAsync(snap with{Title="this is what falling in love feels like - Leon Leiden Remix",Artist="JVKE, Leon Leiden",Duration=TimeSpan.FromSeconds(120)});
 var result=await provider.GetAsync(snap);
 var remix=await remixTask;
 report.Add("Leiden bilingual="+(remix.Document?.Lines.Any(l=>l.Text.Contains("helado",StringComparison.OrdinalIgnoreCase))==true && remix.Document.Lines.Any(l=>l.Text.Contains("falling",StringComparison.OrdinalIgnoreCase))));
 report.Add("Fallback="+(await Fallback.Find(snap with{Artist="Maluma",Title="Junio",Duration=TimeSpan.FromSeconds(169)}))?.Document?.Lines.Count);
 report.Add("LRCLIB="+result.State+" "+result.Document?.Lines.Count);
 Send(new{track=true,changed=true,title="Yellow",artist="Coldplay",playing=true,position=40,duration=267,source="Prueba",rate=1});
 if(result.Document!=null)Send(new{rows=Rows(result,snap.Duration),status="LRCLIB"});
 await Task.Delay(1300);
 report.Add(await web.ExecuteScriptAsync("[document.title,document.getElementById('song').textContent,lines.length,idx,ln.children.length,time(),window.err]"));
 using(var file=File.Create("preview.png"))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
 await Command("mini");await Task.Delay(350);report.Add(await web.ExecuteScriptAsync("document.body.className"));
 await Command("mini");await Task.Delay(250);report.Add(await web.ExecuteScriptAsync("document.body.className"));await web.ExecuteScriptAsync("document.getElementById('demo').click();selectTheme(3);seek(15.88)");await Command("full");await Task.Delay(1400);
 using(var shot=File.Create("todaps.png"))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,shot);
 report.Add(await web.ExecuteScriptAsync("[document.body.className,window.err,ln.innerText,innerWidth,innerHeight]"));
 await Task.Delay(2550);
 foreach(var item in new[]{("cartel",15.88,1),("tunel",19.18,2),("cristal",22.7,0),("vinilo",10.2,4),("orbita",24.2,6),("cine",28.4,7),("mezcla",35.3,3)}){
 await web.ExecuteScriptAsync("selectTheme("+item.Item3+");seek("+item.Item2.ToString(System.Globalization.CultureInfo.InvariantCulture)+")");
 await Task.Delay(780);report.Add(await web.ExecuteScriptAsync("[theme,document.body.dataset.fx,pal,window.err]"));
 using var pic=File.Create(item.Item1+".png");await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,pic);
 }
 report.Add(await web.ExecuteScriptAsync("document.body.className"));await Command("full");File.WriteAllLines("result.txt",report);
 }catch(Exception e){File.WriteAllText("result.txt",e.ToString());}finally{Close();}
 }
}






