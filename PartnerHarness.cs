#if PARTNER_CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace Entryleaf;

// A parent-owned connection to exactly one freshly launched, hash-pinned fixture.
// No external endpoint, listener, target selector, form discovery or arbitrary process input.
internal static class PartnerHarness
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);

    static bool Owned(IntPtr window,Process child) => window!=IntPtr.Zero && !child.HasExited &&
        GetWindowThreadProcessId(window,out var id)!=0 && id==(uint)child.Id;

    static FileStream Pin(string name,string expected)
    {
        string path=Path.Combine(AppContext.BaseDirectory,"partner",name);
        DemoStorage.CheckLocal(path);
        var file=File.OpenRead(path);
        if (Convert.ToHexString(SHA256.HashData(file))==expected) return file;
        file.Dispose();
        throw new InvalidDataException();
    }

    internal static async Task<int> Run(string mode)
    {
        string folder=Path.GetFullPath(@"..\..\..\..\preview\partner",AppContext.BaseDirectory);
        DemoStorage.CheckLocal(folder);
        var path=Path.Combine(folder,mode+".txt");
        if (new FileInfo(path).LinkTarget!=null) return 2;
        File.WriteAllText(path,"");
        void Record(string s) => File.AppendAllText(path,s+"\n");
        string stage="local session";
        try
        {
            using var identity=WindowsIdentity.GetCurrent();
            if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) || !Session.Unlocked())
            {
                Record("BLOCKED session");
                return 3;
            }
            stage="host files";
            using var app=Pin("GardenDesk.exe",VerifiedHost.Exe);
            using var dll=Pin("GardenDesk.dll",VerifiedHost.Dll);
            using var deps=Pin("GardenDesk.deps.json",VerifiedHost.Deps);
            using var runtime=Pin("GardenDesk.runtimeconfig.json",VerifiedHost.Runtime);
            Record("PASS verified independent host files");
            if(mode=="data")
            {
                stage="policy";
                int count=await PartnerSession.CheckPolicy();
                Record($"PASS {count} isolated KDBX policy assertions (simulated window state)");
            }
            stage="provider";
            var session=await PartnerSession.Create();
            var start=new ProcessStartInfo(app.Name){
                WorkingDirectory=Path.GetDirectoryName(app.Name)!,
                UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true
            };
            start.ArgumentList.Add(mode);
            stage="launch";
            using var child=Process.Start(start) ?? throw new IOException();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(mode=="demo"?180:50));
            try
            {
                var token=timeout.Token;
                stage="child identity";
                var hello=(await child.StandardOutput.ReadLineAsync(token))?.Split(' ');
                if (hello is not ["HELLO",var pid,var raw] || pid!=child.Id.ToString() || pid==Environment.ProcessId.ToString() ||
                    !long.TryParse(raw,out var value)) throw new InvalidDataException();
                IntPtr window=(IntPtr)value;
                if (mode=="data" ? value!=0 : !Owned(window,child)) throw new InvalidDataException();
                Record($"PASS Entryleaf PID {Environment.ProcessId} and GardenDesk PID {child.Id}, private channel");
                child.StandardInput.AutoFlush=true;
                await child.StandardInput.WriteLineAsync("READY");
                int lists=0,picks=0,refusals=0;
                bool done=false;
                stage="request";
                while (await child.StandardOutput.ReadLineAsync(token) is string request)
                {
                    if (request=="DONE") { done=true; break; }
                    if (request.Length>32) throw new InvalidDataException();
                    bool Current()=>mode!="data" && Owned(window,child) && GetForegroundWindow()==window && Session.Unlocked();
                    if (!Session.Unlocked()) session.Lock();
                    string result=session.Reply(request,Current(),Environment.TickCount64);
                    if ((result.StartsWith("OFFER ") || result.StartsWith("ALLOW ")) && !Current())
                    {
                        session.Reply("CANCEL",false,Environment.TickCount64);
                        result="DENY";
                    }
                    if(result.StartsWith("OFFER ")) lists++;
                    if(result.StartsWith("ALLOW ")) picks++;
                    if(result=="DENY") refusals++;
                    await child.StandardInput.WriteLineAsync(result);
                }
                stage="host outcome";
                await child.WaitForExitAsync(token);
                Record($"Channel totals: offers={lists} approvals={picks} refusals={refusals}");
                if (!done) throw new EndOfStreamException();
                if (child.ExitCode==31 && mode=="ui" && lists==0 && picks==0 && refusals==1)
                {
                    Record("PASS actual background GardenDesk HWND denied, inputs and suggestions empty");
                    Record("BLOCKED positive UI check: no native foreground after passive wait");
                    return 3;
                }
                if (child.ExitCode!=0)
                {
                    Record(child.ExitCode==3 ? "BLOCKED native foreground or session" : $"FAIL host step {child.ExitCode}");
                    return child.ExitCode;
                }
                if (mode=="data" && (refusals!=3 || picks!=0 || lists!=0)) throw new InvalidDataException();
                if (mode=="ui" && (picks!=1 || lists<4)) throw new InvalidDataException();
                if (mode=="data") Record("PASS detached GardenDesk WPF overlay geometry at 300 and 390 DIP (no interactive handlers)");
                Record(mode switch {
                    "data"=>"PASS other process without a verified foreground window received no suggestions or approvals",
                    "ui"=>"PASS active WPF host: focus, fixed overlay, focus loss, same-title unconnected form, stale click, one invoke, no submit, lock",
                    _=>"Demo closed (manual run, no automatic verdict)"
                });
                return 0;
            }
            finally
            {
                session.Lock();
                child.StandardInput.Close();
                if(!child.HasExited && !child.WaitForExit(1000)) child.Kill();
            }
        }
        catch(Exception ex) { Record("FAIL "+stage+" "+ex.GetType().Name); return 1; }
    }
}
#endif
