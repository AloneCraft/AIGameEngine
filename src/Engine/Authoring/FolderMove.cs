using System.Diagnostics;

namespace AIGameEngine.Authoring;

/// <summary>
/// 作り終えたフォルダーを、使う場所へ移す。作ったばかりのフォルダーは、ウイルス対策や検索の道具が一瞬だけ開いて読む。
/// Windows はその間フォルダーを動かせないので、読み終わるのを待つ。ずっと使われているときは、元の誤りのまま失敗する。
/// </summary>
internal static class FolderMove{
    private static readonly TimeSpan Longest=TimeSpan.FromSeconds(2);

    internal static void Run(string From,string To){
        for(var Clock=Stopwatch.StartNew();;){
            try{
                Directory.Move(From,To);
                return;
            }catch(Exception Error)when(Error is (IOException and not DirectoryNotFoundException) or UnauthorizedAccessException&&Clock.Elapsed<Longest&&Directory.Exists(From)&&!Directory.Exists(To)&&!File.Exists(To)){
                Thread.Sleep(20);
            }
        }
    }
}
