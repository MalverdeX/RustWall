using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading.Tasks;

partial class RustWall {
 static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
 static string LibraryFile=Path.Combine(Home,"library.txt");
 static string root="";
 static int generation;
 static string lastCatalog;
 static FileSystemWatcher watcher;
 static DispatcherTimer debounce;
 static bool IsVideo(string file){
  return file.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)&&!file.EndsWith(".part.mp4",StringComparison.OrdinalIgnoreCase);
 }
 static IEnumerable<string> FilesIn(string body,bool enabled){
  return body.Split('\n').Skip(1).Where(x=>x.Length>2&&x[1]=='|'&&(!enabled||x[0]=='1')).Select(x=>x.Substring(2));
 }
 static void LoadLibrary(){
  string[] saved=!test&&File.Exists(LibraryFile)?File.ReadAllLines(LibraryFile):new string[0];
  root=saved.FirstOrDefault()??"";
  string[] downloads=new string[0];
  if(!test&&Directory.Exists(VideosDir))try{downloads=Directory.GetFiles(VideosDir,"*.mp4");}catch(IOException){}catch(UnauthorizedAccessException){}
  var files=saved.Skip(1).Concat(downloads).Concat(profiles.Values.SelectMany(body=>FilesIn(body,false))).Where(IsVideo).Distinct(Paths).ToArray();
  list.Items.Clear();
  foreach(var f in files.Where(File.Exists))list.Items.Add(new Item(f,false).Row);
  Get<TextBox>("LibraryRoot").Text=root;
 }
 static string SharedBody(string body){
  var active=new HashSet<string>(FilesIn(body,true),Paths);
  return body.Split('\n')[0]+"\n"+String.Join("\n",Items().Select(i=>(active.Contains(i.FileName)?"1|":"0|")+i.FileName));
 }
 static void SaveLibrary(){
  if(test||loading)return;
  string contents=root+"\n"+String.Join("\n",Items().Select(i=>i.FileName));
  if(lastCatalog!=contents){Write(LibraryFile,contents);lastCatalog=contents;}
 }
 static void ChooseFolder(){
  using(var picker=new System.Windows.Forms.FolderBrowserDialog{Description="Selecciona la carpeta de videos",ShowNewFolderButton=false,SelectedPath=root}){
   if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK){
    Get<TextBox>("LibraryRoot").Text=picker.SelectedPath;Scan(picker.SelectedPath);
   }
  }
 }
 static void QueueScan(){
  if(win.Dispatcher.HasShutdownStarted)return;
  win.Dispatcher.BeginInvoke(new Action(()=>{debounce.Stop();debounce.Start();}));
 }
 static void Watch(){
  if(watcher!=null){watcher.Dispose();watcher=null;}
  if(root=="")return;
  watcher=new FileSystemWatcher(root){NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName,IncludeSubdirectories=true};
  watcher.Created+=(s,e)=>QueueScan();watcher.Deleted+=(s,e)=>QueueScan();
  watcher.Renamed+=(s,e)=>QueueScan();watcher.Error+=(s,e)=>QueueScan();
  watcher.EnableRaisingEvents=true;
 }
 static IEnumerable<string> Discover(string path){
  var dirs=new Stack<string>();dirs.Push(path);
  while(dirs.Count>0){
   var folder=dirs.Pop();
   string[] entries;
   try{entries=Directory.GetFiles(folder);
    foreach(var d in Directory.GetDirectories(folder))
     if((File.GetAttributes(d)&FileAttributes.ReparsePoint)==0)dirs.Push(d);
   }catch(UnauthorizedAccessException){if(folder==path)throw;continue;}
   catch(IOException){if(folder==path)throw;continue;}
   foreach(var f in entries)if(IsVideo(f))yield return f;
  }
 }
 static bool Under(string file,string folder){
  return folder!=""&&file.StartsWith(folder.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
 }
 static async void Scan(string value){
  int token=++generation;
  try{
   if(String.IsNullOrWhiteSpace(value)){ChooseFolder();return;}
   string path=Path.GetFullPath(Environment.ExpandEnvironmentVariables(value.Trim().Trim('"')));
   var found=await Task.Run(()=>Discover(path).OrderBy(f=>f,Paths).ToArray());
   if(token!=generation||win.Dispatcher.HasShutdownStarted)return;
   var pool=new HashSet<string>(found,Paths);
   bool swap=!Paths.Equals(root,path);
   var keep=Items().Where(i=>pool.Contains(i.FileName)||(!Under(i.FileName,root)&&!Under(i.FileName,path)&&File.Exists(i.FileName))).ToList();
   foreach(var item in keep)pool.Remove(item.FileName);
   loading=true;
   try{
    var old=Selected();
    foreach(var item in Items().Except(keep).ToArray())list.Items.Remove(item.Row);
    foreach(var f in found.Where(pool.Contains))list.Items.Add(new Item(f,false).Row);
    if(old==null||!keep.Contains(old))list.SelectedIndex=list.Items.Count>0?0:-1;
    root=path;
    if(swap)Get<TextBox>("LibraryRoot").Text=root;
   }finally{loading=false;}
   Changed();SaveLibrary();
   if(swap||watcher==null)Watch();
   Note(found.Length+" MP4 en la carpeta · "+list.Items.Count+" en Biblioteca");
  }catch(Exception ex){if(token==generation)Note("No se pudo leer la carpeta. "+ex.Message);}
 }
 static void LibrarySetup(){
  debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
  debounce.Tick+=delegate{debounce.Stop();if(root!="")Scan(root);};
  var box=Get<TextBox>("LibraryRoot");
  box.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Scan(box.Text);}};
  Click("PickFolder",ChooseFolder);
  Click("ScanFolder",()=>Scan(box.Text));
  win.Closed+=delegate{generation++;debounce.Stop();if(watcher!=null)watcher.Dispose();};
 }
 static void AssignTo(string key,string file){
  if(!File.Exists(file)){Note("El video ya no está disponible.");return;}
  if(!separate)foreach(var m in displays)if(!profiles.ContainsKey(m[0]))profiles[m[0]]=m[0]==displays[0][0]?Serialize():Muted(Serialize());
  SwitchTo(key);AssignVideo(file);
 }
 static void Targets(){
  var active=displays.Select(m=>{
   string body;
   return new HashSet<string>(FilesIn(profiles.TryGetValue(m[0],out body)?body:profiles[""],true),Paths);
  }).ToList();
  foreach(var item in Items()){
   if(item.Targets.Children.Count!=displays.Count||item.Targets.Tag!=displays){
    item.Targets.Tag=displays;item.Targets.Children.Clear();
    foreach(var m in displays){
     string key=m[0];var num=displays.IndexOf(m)+1;
     var b=new Button{Content=num.ToString(),Padding=new Thickness(10,6,10,6),Margin=new Thickness(3,0,0,0),ToolTip="Asignar solo este video a pantalla "+num+" · "+m[1]};
     b.Click+=(s,e)=>{e.Handled=true;AssignTo(key,item.FileName);};
     item.Targets.Children.Add(b);
    }
   }
   for(int j=0;j<active.Count;j++)((Button)item.Targets.Children[j]).Background=Tint(separate&&active[j].Contains(item.FileName));
  }
 }
}
