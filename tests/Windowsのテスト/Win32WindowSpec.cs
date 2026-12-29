using System.Runtime.InteropServices;
using CSharpGameEngine.Platform.Windows;
namespace CSharpGameEngine.Windows.Tests;

public sealed partial class Win32WindowSpec{
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos([Out] int[] Point);

    [Fact,Trait("Category","Unit")]public void TryGetCursorClient(){
        {
            //自動検証の窓は、本物のカーソルを読まない。読むと、検査の間に動かしたマウスで結果が変わる
            using var Window=new Win32Window(new(){Width=320,Height=200,Visible=false,IgnoreDeviceInput=true});
            Assert.Equal((false,0,0),(Window.TryGetCursorClient(out var X,out var Y),X,Y));
        }
        {
            //遊ぶ人の窓は、今までどおり読む。画面のロック中は OS がカーソルを渡さないので、OS の答えに合わせる
            using var Window=new Win32Window(new(){Width=320,Height=200,Visible=false});
            Assert.Equal(GetCursorPos(new int[2]),Window.TryGetCursorClient(out _,out _));
        }
    }
}
