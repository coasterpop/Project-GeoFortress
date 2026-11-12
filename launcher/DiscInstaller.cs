using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Threading;

public static class ExaLauncherStatus
{
    private static T Synchronized<T>(string file,Func<T> action) {
        string key;
        using(var hash=SHA256.Create())
            key=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant()))).Replace("-","");
        using(var mutex=new Mutex(false,"Local\\GeoFortressStatus-"+key)) {
            bool held=false;
            try {
                try { held=mutex.WaitOne(5000); } catch(AbandonedMutexException) { held=true; }
                if(!held) throw new IOException("Timed out waiting for launcher status access.");
                return action();
            } finally { if(held) mutex.ReleaseMutex(); }
        }
    }
    public static string ReadJson(string file) {
        return Synchronized(file,()=> {
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            using(var reader=new StreamReader(stream,Encoding.UTF8,true)) return reader.ReadToEnd();
        });
    }
    public static void WriteJson(string file,string json) {
        if(String.IsNullOrEmpty(file)) return;
        byte[] bytes=new UTF8Encoding(false).GetBytes(json);
        Synchronized(file,()=> {
            for(int attempt=0;;attempt++) {
                try {
                    // Keep the same file: PowerShell readers can deny deletion/rename.
                    using(var stream=new FileStream(file,FileMode.OpenOrCreate,FileAccess.Write,FileShare.ReadWrite)) {
                        stream.Write(bytes,0,bytes.Length);
                        stream.SetLength(bytes.Length);
                        stream.Flush();
                    }
                    return true;
                } catch(IOException error) {
                    int code=error.HResult&65535;
                    if(attempt>=99 || (code!=32 && code!=33)) throw;
                    Thread.Sleep(25);
                }
            }
        });
    }
    public static void WriteInstall(string file,string state,string message,int percent) {
        WriteJson(file,new JavaScriptSerializer().Serialize(new {kind="install",state=state,message=message,percent=percent}));
    }
}

public static class ExaDiscInstaller
{
    public static int ProgressBase = 0;
    private sealed class Entry { public string Path; public long Offset, Size; }
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static void Progress(string file, string state, string message, int percent) {
        percent = ProgressBase + percent * (100 - ProgressBase) / 100;
        ExaLauncherStatus.WriteInstall(file,state,message,percent);
    }
    private static byte[] Read(FileStream stream,long offset,int count) {
        if(offset<0 || count<0 || offset>stream.Length-count) throw new InvalidDataException("The disc contains an out-of-range extent.");
        var data=new byte[count]; stream.Position=offset; int done=0;
        while(done<count) { int n=stream.Read(data,done,count-done); if(n==0) throw new EndOfStreamException(); done+=n; }
        return data;
    }
    private static uint U32(byte[] b,int p) { return BitConverter.ToUInt32(b,p); }
    private static string Hash(byte[] data) { using(var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(data)).Replace("-","").ToLowerInvariant(); }
    private static string SafeName(string value) {
        int version=value.IndexOf(';'); if(version>=0) value=value.Substring(0,version);
        value=value.TrimEnd('.');
        if(value.Length==0 || value=="." || value==".." || value.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || value.EndsWith(" "))
            throw new InvalidDataException("Invalid disc filename.");
        string stem=value.Split('.')[0].ToUpperInvariant();
        if(new[]{"CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}.Contains(stem))
            throw new InvalidDataException("Reserved disc filename.");
        return value;
    }
    private static void Walk(FileStream stream,long extent,int size,string prefix,List<Entry> files,HashSet<long> visited,HashSet<string> names,int depth) {
        if(depth>32 || size>32*1024*1024 || size<0 || !visited.Add(extent)) throw new InvalidDataException("Invalid disc directory structure.");
        byte[] directory=Read(stream,extent,size);
        for(int pos=0;pos<directory.Length;) {
            int length=directory[pos];
            if(length==0) { pos=((pos/2048)+1)*2048; continue; }
            if(length<34 || pos+length>directory.Length) throw new InvalidDataException("Invalid disc directory record.");
            int nameLength=directory[pos+32];
            if(nameLength==0 || 33+nameLength>length) throw new InvalidDataException("Invalid disc directory name.");
            if(nameLength==1 && directory[pos+33]<=1) { pos+=length; continue; }
            string name=SafeName(Encoding.ASCII.GetString(directory,pos+33,nameLength));
            string relative=prefix.Length==0?name:prefix+"/"+name;
            if(!names.Add(relative)) throw new InvalidDataException("Duplicate disc path: "+relative);
            long offset=(long)U32(directory,pos+2)*2048;
            long bytes=U32(directory,pos+10);
            int flags=directory[pos+25];
            if((flags&128)!=0 || directory[pos+26]!=0 || directory[pos+27]!=0) throw new InvalidDataException("Multi-extent or interleaved disc files are unsupported.");
            if(offset<0 || bytes<0 || offset>stream.Length-bytes) throw new InvalidDataException("Truncated disc file: "+relative);
            if((flags&2)!=0) Walk(stream,offset,checked((int)bytes),relative,files,visited,names,depth+1);
            else files.Add(new Entry {Path=relative,Offset=offset,Size=bytes});
            if(files.Count>100000) throw new InvalidDataException("Too many disc files.");
            pos+=length;
        }
    }
    public static void Install(string discFile,string destination,string expectedElfHash,string progressFile) {
        destination=Path.GetFullPath(destination);
        if(Directory.Exists(destination) || File.Exists(destination)) throw new IOException("Game data already exists. The installer never overwrites an installation.");
        string parent=Path.GetDirectoryName(destination);
        Directory.CreateDirectory(parent);
        if((File.GetAttributes(parent)&FileAttributes.ReparsePoint)!=0) throw new IOException("The install directory must not be a link.");
        string staging=Path.Combine(parent,".install-"+Guid.NewGuid().ToString("N"));
        try {
            Progress(progressFile,"installing","Checking NTSC-U disc...",0);
            using(var stream=new FileStream(discFile,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                byte[] descriptor=null;
                for(int sector=16;sector<80;sector++) {
                    var volume=Read(stream,(long)sector*2048,2048);
                    if(Encoding.ASCII.GetString(volume,1,5)!="CD001") throw new InvalidDataException("Select a supported backup file made from your own PS2 game disc.");
                    if(volume[0]==1) { descriptor=volume; break; }
                    if(volume[0]==255) break;
                }
                if(descriptor==null || descriptor[6]!=1 || BitConverter.ToUInt16(descriptor,128)!=2048) throw new InvalidDataException("Unsupported disc filesystem.");
                var files=new List<Entry>();
                Walk(stream,(long)U32(descriptor,158)*2048,checked((int)U32(descriptor,166)),"",files,new HashSet<long>(),new HashSet<string>(StringComparer.OrdinalIgnoreCase),0);
                var elf=files.FirstOrDefault(f=>f.Path.Equals("SLUS_215.67",StringComparison.OrdinalIgnoreCase));
                var cnf=files.FirstOrDefault(f=>f.Path.Equals("SYSTEM.CNF",StringComparison.OrdinalIgnoreCase));
                if(elf==null || cnf==null || cnf.Size>65536 || elf.Size>64*1024*1024) throw new InvalidDataException("Wrong game or region. Shining Force EXA NTSC-U (SLUS-21567) is required.");
                string config=Encoding.ASCII.GetString(Read(stream,cnf.Offset,(int)cnf.Size));
                if(config.IndexOf("SLUS_215.67",StringComparison.OrdinalIgnoreCase)<0 || config.IndexOf("NTSC",StringComparison.OrdinalIgnoreCase)<0)
                    throw new InvalidDataException("SYSTEM.CNF does not match Shining Force EXA NTSC-U.");
                string elfHash=Hash(Read(stream,elf.Offset,(int)elf.Size));
                if(!elfHash.Equals(expectedElfHash,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsupported executable revision or modified disc. Use the original USA SLUS-21567 disc.");
                long total=files.Sum(f=>f.Size);
                if(total>stream.Length) throw new InvalidDataException("Invalid overlapping disc extents.");
                var drive=new DriveInfo(Path.GetPathRoot(destination));
                if(drive.AvailableFreeSpace<total+64*1024*1024) throw new IOException("Not enough free disk space for game data.");
                Directory.CreateDirectory(staging);
                long copied=0; var buffer=new byte[1024*1024];
                foreach(var entry in files) {
                    string output=Path.GetFullPath(Path.Combine(staging,entry.Path.Replace('/',Path.DirectorySeparatorChar)));
                    if(!output.StartsWith(staging+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe extraction path.");
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    stream.Position=entry.Offset; long left=entry.Size;
                    using(var target=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        while(left>0) {
                            int length=stream.Read(buffer,0,(int)Math.Min(buffer.Length,left));
                            if(length==0) throw new EndOfStreamException();
                            target.Write(buffer,0,length); left-=length; copied+=length;
                            Progress(progressFile,"installing","Installing "+entry.Path,(int)(copied*99/Math.Max(1,total)));
                        }
                    }
                }
                File.WriteAllText(Path.Combine(staging,"install.json"),Json.Serialize(new {schema=1,game="SLUS-21567",region="NTSC-U",elfSha256=elfHash,files=files.Select(f=>new {path=f.Path,size=f.Size}).ToArray()}));
            }
            Directory.Move(staging,destination);
            Progress(progressFile,"finished","Game installed. Select Play to start.",100);
        } catch(Exception error) {
            if(Directory.Exists(staging)) Directory.Delete(staging,true);
            Progress(progressFile,"error",error.Message,0);
            throw;
        }
    }
}
