// Build-time only. Generate a reference for the Windows accessibility client already installed.
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.IO;
class Imports : ITypeLibImporterNotifySink {
    [DllImport("oleaut32.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
    static extern void LoadTypeLibEx(string path, int kind, out ITypeLib tlb);
    public void ReportEvent(ImporterEventKind kind, int code, string note) {}
    public Assembly ResolveRef(object tlb) {return null;}
    static void Main(string[] args){
        ITypeLib lib; LoadTypeLibEx(Path.Combine(Environment.SystemDirectory, "UIAutomationCore.dll"),2,out lib);
        string outFile=Path.GetFullPath(args[0]);
        var asm=new TypeLibConverter().ConvertTypeLibToAssembly(lib,outFile,TypeLibImporterFlags.None,new Imports(),null,null,"AccessApi", null);
        asm.Save(Path.GetFileName(outFile));
    }
}
