using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
static class ReleaseCheck
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup
    {
        public int size;
        public string? reserved, desktop, title;
        public int x,y,w,h,cx,cy,fill,flags;
        public ushort show,reserved2;
        public IntPtr data,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessData {public IntPtr h,thread;public int id,tid;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateDesktopW(string n,IntPtr dev, IntPtr dm, int flags, uint access,IntPtr sa);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr d);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr d,out uint code);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcessW(string path,string? args,IntPtr psa,IntPtr tsa,bool inherit,uint flags,IntPtr env,string? cwd,ref Startup startup,out ProcessData p);
    delegate bool EnumCallback(IntPtr h,IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desk,EnumCallback cb,IntPtr arg);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h,StringBuilder text,int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h,int msg,IntPtr w,IntPtr l);
    public static void Test(string path)
    {
        string desk="SubLensVerify"+Guid.NewGuid().ToString("N");
        var desktop=CreateDesktopW(desk,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
        if(desktop==IntPtr.Zero)throw new Exception("No isolated test desktop");
        var start=new Startup {size=Marshal.SizeOf<Startup>(),desktop=desk};
        if(!CreateProcessW(Path.GetFullPath(path),null,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,null,ref start,out var p))
            throw new Exception("Cannot start: "+Marshal.GetLastWin32Error());
        using var child=Process.GetProcessById(p.id);
        try {
            IntPtr found=IntPtr.Zero;
            var watch=Stopwatch.StartNew();
            while(watch.ElapsedMilliseconds<25000 && !child.HasExited && found==IntPtr.Zero)
            {
                EnumDesktopWindows(desktop,(h,arg)=>{
                    GetWindowThreadProcessId(h,out int pid);
                    if(pid!=p.id||!IsWindowVisible(h))return true;
                    var name=new StringBuilder(64);
                    GetWindowTextW(h,name,name.Capacity);
                    if(name.ToString()=="SubLens") found=h;
                    return true;
                },IntPtr.Zero);
                Thread.Sleep(100);
            }
            if(found==IntPtr.Zero)throw new Exception("Published app did not initialize");
            Console.WriteLine("Published copy opened on isolated desktop in "+watch.ElapsedMilliseconds+"ms");
            Thread.Sleep(3500);
            if(child.HasExited)throw new Exception("App exited prematurely");
            if(!PostMessageW(found,0x10,IntPtr.Zero,IntPtr.Zero))throw new Exception("Unable to close test");
            if(!child.WaitForExit(5000)||!GetExitCodeProcess(p.h,out var code)||code!=0)throw new Exception("App did not exit normally");
            Console.WriteLine("Clean startup and shutdown.");
        }
        finally
        {
            if(!child.HasExited) child.Kill();
            CloseHandle(p.h);CloseHandle(p.thread);CloseDesktop(desktop);
        }
    }
}
