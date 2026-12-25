using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AIGameEngine.EngineProbe;

/// <summary>効果の値だけを変えてビルドし直したとき、GPU の計算を翻訳し直さず、絵だけが変わることを測る。動かすのは tests/EffectValuesProbe の写し。</summary>
internal static class EffectValuesProbe{
    private const string Game="EffectValuesProbe",Scene="Scenes/Lvl_EffectValuesProbe.json",Effect="Ember.cs";
    private const int Frames=24,Ticks=2;

    internal static JsonObject Translations(){
        // エンジンのビルドの設定を使うので、写しも tests の下に置く。名前がそのまま exe の名前になる。
        var Name=$"effect-values-{Environment.ProcessId}";
        var Folder=Path.Combine(GameRun.Root(),"tests",Name);
        var Pictures=Directory.CreateTempSubdirectory("effect-values-").FullName;
        try{
            Copy(Path.Combine(GameRun.Root(),"tests",Game),Folder);
            File.Move(Path.Combine(Folder,Game+".csproj"),Path.Combine(Folder,Name+".csproj"));
            var First=Build(Folder,Name);
            var Before=GameRun.Start(Pictures,Name,Frames,Ticks).Picture();
            // 数、曲線の点の数と形、C# に書いた始めの値を、まとめて変える。
            Change(Path.Combine(Folder,Scene),"\"Rate\": 900","\"Rate\": 700");
            Change(Path.Combine(Folder,Scene),"0 0.02, 0.3 0.12, 1 0","0 0.3, 0.2 0.1, 0.4 0.3, 0.6 0.1, 1 0.4");
            Change(Path.Combine(Folder,Scene),"0 4000 2400 800, 1 4000 300 60","200 900 4000");
            Change(Path.Combine(Folder,Effect),"Rise=1.5f","Rise=2.5f");
            var Second=Build(Folder,Name);
            var After=GameRun.Start(Pictures,Name,Frames,Ticks).Picture();
            // 段の計算を変えれば、変えた分だけ翻訳する。数え方が正しいことの確かめ。
            Change(Path.Combine(Folder,Effect),"Spark.Age/Spark.Life","1f-Spark.Age/Spark.Life");
            var Third=Build(Folder,Name);
            return new(){
                ["firstTranslations"]=First,
                ["translationsAfterValues"]=Second,
                ["translationsAfterCode"]=Third,
                ["changedPixels"]=Changed(Before,After)
            };
        }finally{
            if(Directory.Exists(Folder)){Directory.Delete(Folder,true);}
            Directory.Delete(Pictures,true);
        }
    }

    private static void Copy(string From,string To){
        foreach(var Item in Directory.EnumerateFiles(From,"*",SearchOption.AllDirectories)){
            var Place=Path.GetRelativePath(From,Item);
            if(Place.Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj" or ".cge"){continue;}
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(To,Place))!);
            File.Copy(Item,Path.Combine(To,Place));
        }
    }
    private static void Change(string PathName,string Before,string After){
        var Text=File.ReadAllText(PathName);
        if(Text.Split(Before).Length!=2){throw new InvalidDataException($"{PathName} に「{Before}」が 1 つだけあるはずです。");}
        File.WriteAllText(PathName,Text.Replace(Before,After,StringComparison.Ordinal));
    }
    /// <summary>ビルドして、翻訳した計算の数を返す。翻訳しても、中身が前と同じならファイルは書き直されないので、ファイルの時刻では数えない。</summary>
    private static int Build(string Folder,string Name){
        var Info=new ProcessStartInfo("dotnet",["build",Path.Combine(Folder,Name+".csproj"),"--nologo","-m:4","-nodeReuse:false"]){WorkingDirectory=GameRun.Root(),UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEnd();
        Child.WaitForExit();
        if(Child.ExitCode!=0){throw new InvalidOperationException("写したゲームをビルドできません。\n"+Output+Errors.Result);}
        // 翻訳する物が変わっていなければ、行そのものが出ない。
        return Regex.Matches(Output,@"effects: \d+ total, (\d+) built").Sum(static Match=>int.Parse(Match.Groups[1].Value,CultureInfo.InvariantCulture));
    }
    private static int Changed(PngImage Before,PngImage After){
        var Count=0;
        for(var Y=0;Y<Before.Height;Y++){
            for(var X=0;X<Before.Width;X++){
                var (A,B)=(Before.At(X,Y),After.At(X,Y));
                if(Math.Abs(A.R-B.R)+Math.Abs(A.G-B.G)+Math.Abs(A.B-B.B)>12){Count++;}
            }
        }
        return Count;
    }
}
