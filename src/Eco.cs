using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Controls;

partial class RustWall {
 static int Rate(){return new[]{0,24,12,6}[Math.Max(0,Get<ComboBox>("Rate").SelectedIndex)];}
 static void SetRate(int value){Get<ComboBox>("Rate").SelectedIndex=Math.Max(0,Array.IndexOf(new[]{0,24,12,6},value));}
 static readonly object indexLock=new object();
 static string Digest(string file){
  using(var sha=SHA256.Create())
  using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan))
   return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
 }
 // The sidecar identifies the original file, never the encoded copy.
 static void IndexCopies(string dir,string[] paths){
  if(!Directory.Exists(dir))return;
  lock(indexLock){
   var hashes=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
   try{
    foreach(string record in Directory.GetFiles(dir,"*.txt")){
     try{
      var fields=File.ReadAllText(record).Split('|');
      if(fields.Length!=5)continue;
      var video=new FileInfo(Path.ChangeExtension(record,".mp4"));
      if(!video.Exists||video.Length.ToString()!=fields[4])continue;
      var side=Path.ChangeExtension(record,".sha256");
      var old=new FileInfo(fields[0]);
      if(old.Exists){
       if(!File.Exists(side)&&old.Length.ToString()==fields[2]&&old.LastWriteTimeUtc.ToFileTimeUtc().ToString()==fields[1]){
        if(!hashes.ContainsKey(old.FullName))hashes[old.FullName]=Digest(old.FullName);
        Write(side,hashes[old.FullName]);
       }
       continue;
      }
      if(!File.Exists(side))continue;
      var expected=File.ReadAllText(side);
      foreach(var file in paths){
       var src=new FileInfo(file);
       if(!src.Exists||src.Length.ToString()!=fields[2])continue;
       if(!hashes.ContainsKey(file))hashes[file]=Digest(file);
       if(hashes[file]!=expected)continue;
       fields[0]=src.FullName;fields[1]=src.LastWriteTimeUtc.ToFileTimeUtc().ToString();
       Write(record,String.Join("|",fields));break;
      }
     }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
    }
   }catch(IOException){}catch(UnauthorizedAccessException){}
  }
 }
 static void IndexLibrary(){
  if(test)return;
  var paths=Items().Select(i=>i.FileName).Where(IsVideo).ToArray();
  Task.Run(()=>IndexCopies(Path.Combine(Home,"Eco"),paths));
 }
 static void PrepareCopy(string path,int rate,Action<string> report){
  if(rate==0||!File.Exists(path))return;
  var src=new FileInfo(path);
  string key=src.FullName+"|"+src.LastWriteTimeUtc.ToFileTimeUtc()+"|"+src.Length+"|"+rate;
  string id;
  using(var sha=SHA256.Create())id=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","");
  string dir=Path.Combine(Home,"Eco");
  Directory.CreateDirectory(dir);
  string dest=Path.Combine(dir,id+".mp4"),record=Path.Combine(dir,id+".txt");
  if(File.Exists(dest)&&File.Exists(record)&&new FileInfo(dest).Length>0)return;
  IndexCopies(dir,new[]{path});
  foreach(string existing in Directory.GetFiles(dir,"*.txt")){
   var copy=new FileInfo(Path.ChangeExtension(existing,".mp4"));
   if(copy.Exists&&copy.Length>0&&File.ReadAllText(existing)==key+"|"+copy.Length)return;
  }
  string tmp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".part.mp4");
  try{
   string probe="-v error -show_entries format=duration -of default=nw=1:nk=1 ";
   double length=double.Parse(ExecTool("ffprobe",probe+Quote(path)),inv);
   string fps=ExecTool("ffprobe","-v error -select_streams v:0 -show_entries stream=avg_frame_rate -of csv=p=0 "+Quote(path)).Trim();
   var ratio=fps.Split('/');
   if(ratio.Length==2&&double.Parse(ratio[0],inv)/double.Parse(ratio[1],inv)<=rate)return;
   report("Preparando "+rate+" FPS · "+src.Name);
   ExecTool("ffmpeg","-nostdin -v error -threads 3 -progress pipe:1 -nostats -i "+Quote(path)+" -map 0:v:0 -map 0:a:0? -vf fps="+rate+" -c:v libx264 -threads 4 -preset veryfast -crf 16 -pix_fmt yuv420p -refs 1 -bf 0 -c:a copy -movflags +faststart "+Quote(tmp),line=>{
    long us;if(line.StartsWith("out_time_us=")&&long.TryParse(line.Substring(12),out us))
     report("Preparando "+rate+" FPS · "+Math.Min(100,us/10000.0/length).ToString("0")+" % · "+src.Name);
   });
   if(Math.Abs(double.Parse(ExecTool("ffprobe",probe+Quote(tmp)),inv)-length)>.4)throw new Exception("La copia optimizada quedó incompleta.");
   if(cancelled)throw new OperationCanceledException();
   if(!File.Exists(dest))File.Move(tmp,dest);
   Write(Path.ChangeExtension(record,".sha256"),Digest(path));
   Write(record,key+"|"+new FileInfo(dest).Length);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 static void Optimize(){
  int rate=Rate();
  var files=Items().Where(i=>i.Enabled.IsChecked==true&&IsVideo(i.FileName)&&File.Exists(i.FileName)).Select(i=>i.FileName).ToArray();
  if(files.Length==0){Note("Selecciona un video en Biblioteca.");return;}
  if(rate==0){Apply(true);return;}
  if(busy)return;
  var target=current;string snapshot=Bundle();
  Job(async ()=>{
   try{
    await Task.Run(()=>{foreach(var f in files)PrepareCopy(f,rate,msg=>win.Dispatcher.BeginInvoke(new Action(()=>Note(msg))));});
    if(!cancelled&&target==current&&snapshot==Bundle())Apply(true);
    else Note("Copia lista. Pulsa Aplicar fondo para usar tus ajustes actuales.");
   }catch(Exception ex){Note(ex.Message);throw;}
  });
 }
}
