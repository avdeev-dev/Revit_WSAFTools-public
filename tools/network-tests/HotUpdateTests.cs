using System;
using System.IO;
using VKiPT.Utilities.Loader;

internal static class HotUpdateTests
{
    internal static void Run(Action<bool,string> check)
    {
        var release = new Version(4,5,13);
        check(WFAS.HotUpdate.ToolsLoaderVersionPolicy.Matches(new Version(4,5,12,0),release,true,true),"independent Tools loader");
        check(!WFAS.HotUpdate.ToolsLoaderVersionPolicy.Matches(new Version(4,5,12,0),release,false,true),"core version exact");
        check(!WFAS.HotUpdate.ToolsLoaderVersionPolicy.Matches(new Version(4,5,14,0),release,true,true),"future loader rejected");
        check(!WFAS.HotUpdate.ToolsLoaderVersionPolicy.Matches(new Version(4,5,11,0),release,true,true),"pre-migration independent loader rejected");
        check(!WFAS.HotUpdate.ToolsLoaderVersionPolicy.Matches(new Version(4,5,12,1),release,true,true),"nonzero revision rejected");
        string id="0123456789abcdef0123456789abcdef",hash=new string('a',64);
        string text=id+"\n"+hash+"\n4.5.8\n";
        check(HotUpdateRequest.TryParse(text,out var r)&&r.Id==id&&r.Hash==hash.ToUpperInvariant()&&r.Version==new Version(4,5,8,0),"hot request parsing");
        check(HotUpdateRequest.TryParse(r.Text,out var round)&&round.Key==r.Key,"hot request roundtrip");
        check(!HotUpdateRequest.TryParse("../evil\n"+hash+"\n4.5.8",out _),"hot request path traversal");
        check(!HotUpdateRequest.TryParse(id+"\n"+new string('x',64)+"\n4.5.8",out _),"hot request invalid SHA");
        check(!HotUpdateRequest.TryParse(id+"\n"+hash+"\n4.5.8.1",out _),"hot request invalid version");
        check(!HotUpdateRequest.TryParse(text+"extra",out _),"hot request extra fields");
        check(!HotUpdateRequest.TryParse(id+"\n\n"+hash+"\n4.5.8",out _),"hot request blank field");
        check(HotUpdateRequest.TryParse(text.Replace("\n","\r\n"),out _),"hot request Windows newlines");
        check(HotUpdateRequest.Newer(new Version(4,5,9,0),r.Version)&&!HotUpdateRequest.Newer(r.Version,r.Version)&&!HotUpdateRequest.Newer(new Version(4,5,7,0),r.Version),"hot request strict forward versions");
        check(HotUpdateRequest.IsYear("2024")&&HotUpdateRequest.IsYear("2027")&&!HotUpdateRequest.IsYear("../2024"),"hot request year bounds");
        string dir=Path.Combine(Path.GetTempPath(),"wfas-hot-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file=Path.Combine(dir,"pending.txt");
            HotUpdateRequest.AtomicWrite(file,r.Text,false);
            check(HotUpdateRequest.ReadSmall(file)==r.Text,"hot request atomic publish");
            HotUpdateRequest.AtomicWrite(file,"next",true);
            check(HotUpdateRequest.ReadSmall(file)=="next","hot request atomic replace");
            string status=r.Status(dir);
            HotUpdateRequest.AtomicWrite(status,"activated\n",false);
            bool collision=false;
            try{HotUpdateRequest.AtomicWrite(status,"failed\n",false);}catch(IOException){collision=true;}
            check(collision&&HotUpdateRequest.ReadSmall(status)=="activated\n","hot acknowledgement immutable");
            check(r.Package(dir)==Path.Combine(dir,id,"package.zip"),"hot package path");
            File.WriteAllText(file,new string('x',8193));
            bool limit=false;
            try{HotUpdateRequest.ReadSmall(file);}catch(InvalidDataException){limit=true;}
            check(limit,"hot request bounded read");
        }
        finally{Directory.Delete(dir,true);}
    }
}
