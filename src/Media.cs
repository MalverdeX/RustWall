using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using System.Web.Script.Serialization;

partial class RustWall {
 class StreamInfo {
  public string url {get;set;}
  public string vcodec {get;set;}
  public string acodec {get;set;}
  public string protocol {get;set;}
  public int? height {get;set;}
  public double? tbr {get;set;}
 }
 class SourceInfo {
  public string title,thumbnail,local,videoId;
  public double duration;
  public StreamInfo[] formats;
  public StreamInfo audio;
 }
 static SourceInfo source;
 static string output;
 static bool outputAudio;
 static bool busy;
 static volatile bool cancelled;

 static readonly CultureInfo inv=CultureInfo.InvariantCulture;
 static string VideosDir {get{
  const string key=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
  var dir=Registry.GetValue(key,"{374DE290-123F-4565-9164-39C4925E467B}",null) as string;
  if(String.IsNullOrWhiteSpace(dir))dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
  return Path.Combine(Environment.ExpandEnvironmentVariables(dir),"RustWall");
 }}
 static TextBox Box(string id){return Get<TextBox>(id);}
 static void Say(string msg){Get<TextBlock>("Job").Text=msg;}
 static string Tool(string name){
  var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WinGet");
  var dirs=new List<string>{Path.Combine(root,"Links")};
  foreach(var scope in new[]{EnvironmentVariableTarget.Process,EnvironmentVariableTarget.User,EnvironmentVariableTarget.Machine})
   dirs.AddRange((Environment.GetEnvironmentVariable("PATH",scope)??"").Split(';'));
  foreach(string d in dirs){
   try{var path=Path.Combine(Environment.ExpandEnvironmentVariables(d.Trim('"')),name+".exe");
    if(Path.IsPathRooted(path)&&File.Exists(path))return path;}catch(ArgumentException){}
  }
  return null;
 }
 static string Quote(string s){
  if(s.IndexOfAny(new[]{'"','\r','\n','\0'})>=0)throw new Exception("Ruta o enlace no válido.");
  return "\""+s+"\"";
 }
 static string ExecTool(string exe,string args,Action<string> progress=null,string cwd=null){
  if(cancelled)throw new OperationCanceledException();
  var file=Tool(exe);
  if(file==null)throw new Exception("Falta "+exe+". Instala las herramientas de descarga.");
  var psi=new ProcessStartInfo(file,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,WorkingDirectory=cwd??Home};
  var deno=Tool("deno");
  if(deno!=null)psi.EnvironmentVariables["PATH"]=Path.GetDirectoryName(deno)+";"+psi.EnvironmentVariables["PATH"];
  using(var proc=Process.Start(psi)){

   {
    var clock=Stopwatch.StartNew();
    long last=0,lastPosition=-1;
    var data=new StringBuilder();
    var errors=new StringBuilder();
    object gate=new object();
    Action<string,bool> receive=(line,stderr)=>{
     if(line==null)return;
     lock(gate){
      bool tick=line.StartsWith("out_time_us=")||line.StartsWith("[download]");
      long us=0;
      bool advanced=line.StartsWith("out_time_us=")&&long.TryParse(line.Substring(12),out us)&&us>lastPosition;
      if(advanced)lastPosition=us;
      if(advanced||line.StartsWith("[download]")||(!stderr&&progress==null))
       System.Threading.Interlocked.Exchange(ref last,clock.ElapsedMilliseconds);
      if(stderr&&!tick){if(errors.Length>32000)errors.Remove(0,16000);errors.AppendLine(line);}
      if(progress!=null){if(!stderr||tick)progress(line);}
      else if(!stderr)data.AppendLine(line);
     }
    };
    proc.OutputDataReceived+=(o,e)=>receive(e.Data,false);
    proc.ErrorDataReceived+=(o,e)=>receive(e.Data,true);
    proc.BeginOutputReadLine();proc.BeginErrorReadLine();
    while(!proc.WaitForExit(250)){
     if(!cancelled&&clock.ElapsedMilliseconds-System.Threading.Interlocked.Read(ref last)<(exe=="winget"?180000:45000))continue;
     if(!proc.HasExited){
      var stop=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),"/PID "+proc.Id+" /T /F"){UseShellExecute=false,CreateNoWindow=true};
      using(var killer=Process.Start(stop))killer.WaitForExit(4000);
      if(!proc.HasExited)proc.Kill();
     }
     if(cancelled)throw new OperationCanceledException();
     throw new TimeoutException("Sin avance durante 45 segundos. Comprueba la conexión y vuelve a intentarlo.");
    }
    proc.WaitForExit();
    if(cancelled)throw new OperationCanceledException();
    if(proc.ExitCode!=0){
     var reason=errors.ToString();
     if(reason.Contains("Private video")||reason.Contains("Sign in"))throw new Exception("YouTube requiere iniciar sesión o restringe este video. Prueba otro enlace público.");
     if(reason.Contains("Permission denied")||reason.Contains("Error opening output"))throw new Exception("No se pudo escribir el MP4. Comprueba los permisos de Descargas y la protección de carpetas de Windows.");
     if(reason.Contains("No space left"))throw new Exception("No hay espacio suficiente para guardar el video.");
     if(reason.Contains("Requested format is not available"))throw new Exception("Esta resolución ya no está disponible. Vuelve a analizar el enlace.");
     if(reason.Contains("403"))throw new Exception("YouTube rechazó la descarga. Vuelve a analizar el enlace o actualiza yt-dlp.");
     throw new Exception(exe=="yt-dlp"?"No se pudo analizar el video. Comprueba el enlace, la conexión y la versión de yt-dlp.":exe=="winget"?"WinGet no pudo completar la instalación. Comprueba el instalador de aplicaciones de Windows.":"No se pudo procesar el video. Comprueba el archivo, el espacio disponible o prueba otra calidad.");
    }
    return data.ToString();
   }
  }
 }
 static string VideoId(string link){
  Uri u;
  if(!Uri.TryCreate(link.Trim(),UriKind.Absolute,out u)||(u.Scheme!="http"&&u.Scheme!="https")||!u.IsDefaultPort||u.UserInfo!="")return null;
  string id="";
  if(u.Host=="youtu.be")id=u.AbsolutePath.Trim('/');
  else if(u.Host=="youtube.com"||u.Host=="www.youtube.com"||u.Host=="m.youtube.com"||u.Host=="music.youtube.com"){
   if(u.AbsolutePath=="/watch")id=Regex.Match(u.Query,@"[?&]v=([^&]+)").Groups[1].Value;
   else id=Regex.Match(u.AbsolutePath,@"^/(?:shorts|embed|live)/([^/]+)/?$").Groups[1].Value;
  }
  return Regex.IsMatch(id,@"^[a-zA-Z0-9_-]{11}$")?id:null;
 }
 static SourceInfo ReadSource(string value,bool local){
  if(local){
   var time=ExecTool("ffprobe","-v error -show_entries format=duration -of default=nw=1:nk=1 "+Quote(value));
   var tracks=ExecTool("ffprobe","-v error -show_entries stream=codec_type -of csv=p=0 "+Quote(value));
   if(!tracks.Contains("video"))throw new Exception("El archivo no tiene video.");
   return new SourceInfo{local=value,title=Path.GetFileNameWithoutExtension(value),duration=double.Parse(time,inv),audio=tracks.Contains("audio")?new StreamInfo():null};
  }
  var id=VideoId(value);
  if(id==null)throw new Exception("Pega un enlace de video de YouTube o youtu.be.");
  var json=ExecTool("yt-dlp","--ignore-config --no-playlist --no-cache-dir --no-warnings --encoding utf-8 --socket-timeout 15 --retries 1 --dump-single-json https://www.youtube.com/watch?v="+id);
  var info=new JavaScriptSerializer{MaxJsonLength=32000000}.Deserialize<SourceInfo>(json);
  info.local=null;info.videoId=id;
  if(info.duration<=0||info.formats==null)throw new Exception("Se necesita un video con duración definida.");
  var all=info.formats.Where(f=>f.protocol=="https"||f.protocol=="m3u8_native"||f.protocol=="m3u8").ToArray();
  info.audio=all.Where(f=>f.acodec!=null&&f.acodec!="none").OrderByDescending(f=>f.vcodec=="none").ThenByDescending(f=>f.tbr).FirstOrDefault();
  info.formats=all.Where(f=>f.height>0&&f.vcodec!="none"&&f.vcodec!=null).GroupBy(f=>f.height).OrderByDescending(g=>g.Key)
   .Select(g=>g.OrderByDescending(f=>f.vcodec.StartsWith("avc1")).ThenByDescending(f=>f.tbr).First()).ToArray();
  if(info.formats.Length==0)throw new Exception("YouTube no ofrece formatos de video compatibles para este enlace.");
  info.thumbnail="https://i.ytimg.com/vi/"+id+"/hqdefault.jpg";return info;
 }
 static string Stamp(double seconds){
  long n=(long)Math.Round(seconds*1000);
  return String.Format(inv,"{0:00}:{1:00}:{2:00}",n/3600000,n/60000%60,n/1000%60)+(n%1000==0?"":"."+(n%1000).ToString("000"));
 }
 static double Seconds(string text){
  string[] parts=text.Trim().Replace(',','.').Split(':');
  if(parts.Length>3)return -1;
  double n=0;
  for(int i=0;i<parts.Length;i++){
   double x;
   if(!double.TryParse(parts[i],i==parts.Length-1?NumberStyles.AllowDecimalPoint:NumberStyles.None,inv,out x)||double.IsNaN(x)||x<0||x>999999||(i>0&&x>=60))return -1;
   n=n*60+x;
  }return n;
 }
 static void Range(){
  if(source==null)return;
  double a=Seconds(Box("InTime").Text),b=Seconds(Box("OutTime").Text);
  bool ok=a>=0&&b>a&&b<=source.duration+.001;
  Get<Button>("Export").IsEnabled=ok;
  Get<TextBlock>("Length").Text=ok?Stamp(b-a):"Rango inválido";
 }
 static void Whole(){if(source!=null){Box("InTime").Text="00:00";Box("OutTime").Text=Stamp(source.duration);Range();}}
 static string SaveClip(SourceInfo info,int index,double start,double end,bool sound,string dir,Action<double,string> update){
  if(info.local!=null)return EncodeClip(info,index,start,end,sound,dir,update);
  if(start<0||end<=start||end>info.duration+.001)throw new Exception("Revisa el intervalo.");
  bool whole=start==0&&Math.Abs(end-info.duration)<.001;
  // Refresh the signed media URLs and let yt-dlp handle the site's transport.
  var workspace=Path.Combine(Path.GetTempPath(),"RustWall-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(workspace);
  try{
   string height=info.formats[index].height.Value.ToString(inv);
   string filter="[height="+height+"]";
   bool audio=sound&&info.audio!=null;
   string format=audio?"bv"+filter+"[vcodec^=avc1][protocol=https]+ba[acodec^=mp4a]/bv"+filter+"+ba/b"+filter:"bv"+filter+"[vcodec^=avc1][protocol=https]/bv"+filter+"/b"+filter;
   string section=whole?"":" --download-sections "+Quote("*"+start.ToString("0.###",inv)+"-"+end.ToString("0.###",inv))+(start>0?" --force-keyframes-at-cuts":"")+" --downloader-args "+Quote("ffmpeg_o:-progress pipe:2");
   var ffmpeg=Tool("ffmpeg");
   if(ffmpeg==null)throw new Exception("Instala FFmpeg para guardar el MP4.");
   update(0,whole?"Descargando con yt-dlp…":"Preparando el fragmento…");
   string args="--ignore-config --no-playlist --no-cache-dir --no-warnings --encoding utf-8 --socket-timeout 20 --retries 2 --newline --no-colors --progress-delta 0.5 --ffmpeg-location "+Quote(ffmpeg)+" -f "+Quote(format)+section+" --merge-output-format mkv -o "+Quote("media.%(ext)s")+" https://www.youtube.com/watch?v="+info.videoId;
   double last=0;
   var elapsed=Stopwatch.StartNew();
   long previousUs=0;
   Action<string> report=line=>{
    long us;
    if(line.StartsWith("out_time_us=")&&long.TryParse(line.Substring(12),out us)&&us>previousUs){
     previousUs=us;
     double pos=us/1000000.0,rate=pos/Math.Max(.01,elapsed.Elapsed.TotalSeconds);
     last=Math.Max(last,Math.Min(80,pos*80/(end-start)));
     update(last,"Descargando · "+rate.ToString("0.0")+"× · Quedan "+Stamp(Math.Ceiling(Math.Max(0,end-start-pos)/rate)));
     return;
    }
    var m=Regex.Match(line,@"^\[download\]\s+([\d.]+)%.*? at\s+(\S+)\s+ETA\s+(\S+)");
    double value;
    if(m.Success&&double.TryParse(m.Groups[1].Value,NumberStyles.Float,inv,out value)){
     last=Math.Max(last,value*.45);
     update(last,"Descarga · "+m.Groups[2].Value+" · "+m.Groups[3].Value);
    }
   };
   try{ExecTool("yt-dlp",args,report,workspace);}
   catch(Exception ex){
    if(cancelled||whole||(!(ex is TimeoutException)&&!ex.Message.Contains("rechazó")&&!ex.Message.Contains("analizar")))throw;
    update(0,"Probando otra fuente para el mismo intervalo…");
    elapsed.Restart();last=0;previousUs=0;
    string alt=audio?"bv"+filter+"[protocol^=m3u8]+ba[protocol^=m3u8]":"bv"+filter+"[protocol^=m3u8]";
    ExecTool("yt-dlp",args.Replace(Quote(format),Quote(alt)).Replace("media.%","retry.%"),report,workspace);
   }
   var file=Directory.GetFiles(workspace).OrderByDescending(f=>Path.GetFileName(f).StartsWith("retry.")).FirstOrDefault(f=>Regex.IsMatch(Path.GetFileName(f),@"^(media|retry)\.(mp4|mkv|webm|mov)$"));
   if(file==null)throw new Exception("La descarga no generó un video compatible.");
   double actual=double.Parse(ExecTool("ffprobe","-v error -show_entries format=duration -of default=nw=1:nk=1 "+Quote(file)),inv);
   if(Math.Abs(actual-(end-start))>(whole?Math.Max(1,info.duration*.001):.5))throw new Exception("YouTube entregó una duración inesperada. Vuelve a analizar el video.");
   if(audio&&!ExecTool("ffprobe","-v error -select_streams a -show_entries stream=codec_type -of csv=p=0 "+Quote(file)).Contains("audio"))throw new Exception("La descarga llegó sin la pista de audio seleccionada.");
   var local=new SourceInfo{title=info.title,local=file,duration=actual,audio=audio?info.audio:null};
   bool copy=ExecTool("ffprobe","-v error -select_streams v:0 -show_entries stream=codec_name -of csv=p=0 "+Quote(file)).Trim()=="h264";
   double basePct=Math.Max(50,last);
   update(basePct,"Preparando MP4…");
   return EncodeClip(local,0,0,whole?actual:Math.Min(actual,end-start),audio,dir,(pct,msg)=>update(basePct+pct*(100-basePct)/100,"Guardando · "+msg),start,copy);
  }finally{
   foreach(string f in Directory.GetFiles(workspace))try{File.Delete(f);}catch(IOException){}
   try{Directory.Delete(workspace);}catch(IOException){}
  }
 }
 static string EncodeClip(SourceInfo info,int index,double start,double end,bool sound,string dir,Action<double,string> update,double offset=0,bool copy=false){
  if(start<0||end<=start||end>info.duration+.001)throw new Exception("Revisa el intervalo.");
  Directory.CreateDirectory(dir);
  double length=end-start;
  string video=info.local;
  string duration=length.ToString("0.###",inv);
  string input=" -ss "+start.ToString("0.###",inv)+" -t "+duration+" -i ";
  string key=Guid.NewGuid().ToString("N");
  string tmp=Path.Combine(dir,"."+key+".part.mp4");
  string title=String.Join("_",(info.title??"RustWall").Split(Path.GetInvalidFileNameChars())).Trim();
  if(title.Length>65)title=title.Substring(0,65);
  string result=Path.Combine(dir,title+" - "+Stamp(offset+start).Replace(':','-')+" a "+Stamp(offset+end).Replace(':','-')+" "+key.Substring(0,6)+".mp4");
  try{
   string args="-nostdin -hide_banner -v error -progress pipe:1 -nostats"+input+Quote(video);
   args+=" -t "+duration+" -map 0:v:0 "+(sound&&info.audio!=null?"-map 0:a:0 -c:a aac -b:a 192k":"-an");
   args+=" -map_metadata -1 -map_chapters -1 "+(copy?"-c:v copy":"-vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -c:v libx264 -threads 4 -preset veryfast -crf 17 -pix_fmt yuv420p")+" -movflags +faststart "+Quote(tmp);
   var timer=Stopwatch.StartNew();
   ExecTool("ffmpeg",args,line=>{
    long us;if(!line.StartsWith("out_time_us=")||!long.TryParse(line.Substring(12),out us)||us<=0)return;
    double pos=us/1000000.0,rate=pos/Math.Max(.01,timer.Elapsed.TotalSeconds);
    update(Math.Min(99,pos*100/length),rate.ToString("0.0")+"×   ·   Quedan "+Stamp(Math.Ceiling(Math.Max(0,length-pos)/rate)));
   });
   double actual=double.Parse(ExecTool("ffprobe","-v error -show_entries format=duration -of default=nw=1:nk=1 "+Quote(tmp)),inv);
   if(actual<=0||Math.Abs(actual-length)>Math.Max(.5,length*.001))throw new Exception("El fragmento quedó incompleto. Prueba otra calidad.");
   if(cancelled)throw new OperationCanceledException();
   File.Move(tmp,result);return result;
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }

 static void ShowPart(string id,bool show){Get<FrameworkElement>(id).Visibility=show?Visibility.Visible:Visibility.Collapsed;}
 static void CheckTools(){
  ShowPart("ToolsInstall",new[]{"ffmpeg","ffprobe","yt-dlp","deno"}.Any(n=>Tool(n)==null));
 }
 static async void Job(Func<Task> work){
  if(busy)return;
  busy=true;cancelled=false;
  Get<StackPanel>("Sources").IsEnabled=Get<Border>("Editor").IsEnabled=Get<Button>("ToolsInstall").IsEnabled=false;
  ShowPart("Finished",false);ShowPart("Meter",true);ShowPart("CancelJob",true);
  var bar=Get<ProgressBar>("Meter");bar.IsIndeterminate=true;bar.Value=0;
  try{await work();}
  catch(Exception ex){Say(cancelled?"Operación cancelada.":ex.Message);}
  finally{
   busy=false;Get<StackPanel>("Sources").IsEnabled=Get<Border>("Editor").IsEnabled=Get<Button>("ToolsInstall").IsEnabled=true;
   ShowPart("Meter",false);ShowPart("CancelJob",false);CheckTools();
  }
 }
 static void Inspect(string path,bool local){
  Job(async ()=>{
   source=null;ShowPart("Editor",false);Say(local?"Leyendo el archivo…":"Consultando formatos de YouTube…");
   var info=await Task.Run(()=>ReadSource(path,local));
   if(cancelled)throw new OperationCanceledException();
   ShowSource(info,local);
  });
 }
 static void ShowSource(SourceInfo info,bool local){
   source=info;
   var cb=Get<ComboBox>("Resolution");cb.Items.Clear();
   if(local)cb.Items.Add("Original");else foreach(var f in info.formats)cb.Items.Add(f.height+"p");
   cb.SelectedIndex=0;cb.IsEnabled=!local;
   Get<TextBlock>("ClipTitle").Text=info.title;
   Get<TextBlock>("ClipInfo").Text=Stamp(info.duration)+(local?"   ·   Archivo local":"   ·   YouTube")+(info.audio==null?"   ·   Sin pista de audio":"");
   Get<Image>("Thumb").Source=local||info.thumbnail==null?null:new BitmapImage(new Uri(info.thumbnail));
   ShowPart("Thumb",!local);
   Get<CheckBox>("Sound").IsEnabled=info.audio!=null;Set("Sound",false);
   Get<Button>("Export").Content=local?"Guardar recorte":"Descargar MP4";
   Whole();ShowPart("Editor",true);Say("Edita el intervalo o conserva el video completo.");
 }
 static void ExportClip(){
  var info=source;if(info==null)return;
  int resolution=Get<ComboBox>("Resolution").SelectedIndex;
  double a=Seconds(Box("InTime").Text),b=Seconds(Box("OutTime").Text);
  bool sound=On("Sound");
  Job(async ()=>{
   Say(info.local==null?"Conectando con YouTube…":"Preparando recorte…");
   output=await Task.Run(()=>SaveClip(info,resolution,a,b,sound,VideosDir,(percent,msg)=>{
    win.Dispatcher.BeginInvoke(new Action(()=>{if(!busy||cancelled)return;var bar=Get<ProgressBar>("Meter");bar.IsIndeterminate=false;bar.Value=percent;Say(percent.ToString("0")+" %   ·   "+msg);}));
   }));
   // Keep the active playback list intact until the user assigns the new file.
   outputAudio=sound;if(!Items().Any(i=>Paths.Equals(i.FileName,output)))list.Items.Add(new Item(output,false).Row);Changed();ShowPart("Finished",true);
   Say("Guardado en Descargas › RustWall y añadido a la lista actual. "+Path.GetFileName(output));
  });
 }
 static void MediaSetup(){
  Say("Pega un enlace de YouTube o selecciona un archivo para recortarlo.");
  Click("Inspect",()=>Inspect(Box("Link").Text,false));
  Box("Link").TextChanged+=delegate{source=null;ShowPart("Editor",false);ShowPart("Finished",false);};
  Click("Local",()=>{var dialog=new OpenFileDialog{Filter="Videos|*.mp4;*.mkv;*.mov;*.webm;*.m4v"};if(dialog.ShowDialog(win)==true)Inspect(dialog.FileName,true);});
  Click("FromList",()=>{var item=Selected();if(item==null||!IsVideo(item.FileName))Say("Primero selecciona un video en Biblioteca.");else Inspect(item.FileName,true);});
  Click("Folder",()=>{Directory.CreateDirectory(VideosDir);Process.Start(new ProcessStartInfo(VideosDir){UseShellExecute=true});});
  Click("Whole",Whole);Click("Export",ExportClip);
  Click("CancelJob",()=>{cancelled=true;Say("Cancelando…");});
  foreach(var id in new[]{"InTime","OutTime"})Box(id).TextChanged+=delegate{Range();};
  Click("UseClip",()=>{AssignVideo(output);Set("Tab0",true);});
  Click("ViewClip",()=>PreviewFile(output,outputAudio));
  Click("ToolsInstall",()=>Job(async ()=>{
   Say("Instalando yt-dlp y sus dependencias con WinGet…");
   await Task.Run(()=>{foreach(var pkg in new[]{"yt-dlp.FFmpeg","DenoLand.Deno","yt-dlp.yt-dlp"}){
    string tool=pkg=="yt-dlp.FFmpeg"?"ffmpeg":pkg=="DenoLand.Deno"?"deno":"yt-dlp";
    if(Tool(tool)==null||(tool=="ffmpeg"&&Tool("ffprobe")==null))ExecTool("winget","install --exact --source winget --silent --disable-interactivity --id "+pkg);
   }});
   Say("Instalación terminada. Vuelve a analizar el video.");
  }));
  win.Closing+=(s,e)=>{if(busy){e.Cancel=true;Set("Tab5",true);Say("Espera a que termine o cancela la operación antes de cerrar.");}};
 }
 static void MediaTest(){
  try{
   if(VideoId("https://youtube.com.invalid/watch?v=YE7VzlLtp-4")!=null||Seconds("1:60")>=0||Seconds("01:02:15")!=3735)throw new Exception("validation");
   var input=File.ReadAllText("source.txt").Trim();
   var info=ReadSource(input,File.Exists(input));
   var index=info.local!=null?0:Array.FindIndex(info.formats,f=>f.height>=360&&f.height<=720);
   if(index<0)index=0;
   bool online=info.local==null;
   double a=online?124:1;
   var result=SaveClip(info,index,a,a+3.5,!File.Exists("mute.txt"),Environment.CurrentDirectory,(p,m)=>File.AppendAllText("media.log",m+"\n"));
   File.WriteAllText("result.txt",result);
  }catch(Exception e){File.WriteAllText("media-error.txt",e.ToString());}
 }
}
