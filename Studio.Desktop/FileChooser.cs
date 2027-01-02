using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>Windows の「ファイルを開く」画面。</summary>
internal static class FileChooser{
    private const int MostLetters=32768;
    private const int AllowMany=0x200,PathMustExist=0x800,FileMustExist=0x1000,KeepFolder=0x8,Explorer=0x80000;

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Request{
        public int Size;
        public nint Owner,Instance;
        public string Filter;
        public nint CustomFilter;
        public int MostCustomFilter,FilterIndex;
        public nint File;
        public int MostFile;
        public nint FileTitle;
        public int MostFileTitle;
        public string? InitialFolder;
        public string Title;
        public int Flags;
        public short FileOffset,FileExtension;
        public string? DefaultExtension;
        public nint CustomData,Hook;
        public string? Template;
        public nint Reserved;
        public int ReservedNumber,MoreFlags;
    }
    [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,EntryPoint="GetOpenFileNameW")]
    private static extern bool GetOpenFileName(ref Request Asked);
    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();

    /// <summary>選んだファイルのフルパス。やめたときは空。Studio の描画を止めないように、別のスレッドで出す。</summary>
    [SupportedOSPlatform("windows")]
    internal static Task<string[]> Pick(Window? Owner,string Title,string Patterns){
        var Done=new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var Handle=HandleOf(Owner);
        var Turn=new Thread(()=>{
            try{Done.SetResult(Show(Handle,Title,Patterns));}
            catch(Exception Error)when(!Contracts.ExceptionGuard.IsFatal(Error)){Done.SetException(Error);}
        }){IsBackground=true};
        Turn.SetApartmentState(ApartmentState.STA);
        Turn.Start();
        return Done.Task;
    }
    internal static nint HandleOf(Window? Owner){
        if(Owner==null||Uno.UI.Xaml.WindowHelper.GetNativeWindow(Owner) is not {} Native){return 0;}
        return Native.GetType().GetProperty("Hwnd")?.GetValue(Native) is nint Found?Found:0;
    }
    private static string[] Show(nint Owner,string Title,string Patterns){
        var Letters=Marshal.AllocHGlobal(MostLetters*2);
        try{
            Marshal.WriteInt16(Letters,0);
            var Asked=new Request{
                Size=Marshal.SizeOf<Request>(),Owner=Owner,Filter=T($"{Title}（{Patterns}）\0{Patterns}\0",$"{Title} ({Patterns})\0{Patterns}\0",$"{Title} ({Patterns})\0{Patterns}\0",$"{Title}（{Patterns}）\0{Patterns}\0",$"{Title} ({Patterns})\0{Patterns}\0"),FilterIndex=1,
                File=Letters,MostFile=MostLetters,Title=Title,Flags=AllowMany|PathMustExist|FileMustExist|KeepFolder|Explorer,
            };
            if(!GetOpenFileName(ref Asked)){
                var Code=CommDlgExtendedError();
                if(Code!=0){throw new IOException(T($"ファイルを選ぶ画面を出せませんでした（{Code}）。",$"Couldn't open the file chooser ({Code}).",$"No se pudo abrir el selector de archivos ({Code}).",$"无法打开文件选择画面（{Code}）。",$"파일 선택 화면을 열지 못했습니다({Code})."));}
                return [];
            }
            return Split(Marshal.PtrToStringUni(Letters,MostLetters));
        }finally{Marshal.FreeHGlobal(Letters);}
    }
    /// <summary>1 つならフルパス、2 つ以上ならフォルダーと名前が、0 で区切って並ぶ。</summary>
    private static string[] Split(string Letters){
        var Parts=Letters[..Letters.IndexOf("\0\0",StringComparison.Ordinal)].Split('\0');
        return Parts.Length==1?Parts:[..Parts.Skip(1).Select(Name=>Path.Combine(Parts[0],Name))];
    }
}
