using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
internal static class Program{
    private static int Main(string[] Args){
        Console.OutputEncoding=Encoding.UTF8;
        if(Args.Length<3||!Directory.Exists(Args[0])||!Directory.Exists(Args[1])){
            Console.Error.WriteLine("使い方: UnrealImport 書き出したフォルダー ゲームのフォルダー 名前空間 [マップの場所の一部] [使う分だけ]\n"
                +"例: UnrealImport G:/UE/取り出し/ContentExamples Games/UE見本 UE見本 Blueprint_Overview");
            return 2;
        }
        var Clock=Stopwatch.StartNew();
        var Source=new Source(Path.GetFullPath(Args[0]),Path.GetFullPath(Args[1]),Args[2]);
        var Filter="";
        if(Args.Length>3){ Filter=Args[3]; }
        List<string> Packages(string Extension)=>[.. Directory.EnumerateFiles(Source.From,"*"+Extension,SearchOption.AllDirectories)
            .Select(File_=>"/"+Path.GetRelativePath(Source.From,File_)[..^Extension.Length].Replace('\\','/')).Order(StringComparer.Ordinal)];
        var Parts=Packages(".parts.json");
        var Levels=Packages(".map.json");
        // 名前は、取り込む範囲によらず同じになるように、先に全部決める。
        foreach(var Package in Parts){ Source.NameOf(Package); }
        foreach(var Package in Levels){ Source.NameOf(Package); }
        var Materials=new Materials(Source);
        var Convert=new Convert(Source,Materials);
        if(Filter=="材質"){
            // 全部の材質だけを直す。計算が翻訳できるかを確かめるときに使う。
            foreach(var Package in Packages(".gltf")){ Materials.Import(Package+".x"); }
            Materials.Finish();
            Report(Source,[],null);
            return 0;
        }
        if(Filter=="粒"){
            // 粒子の計算だけを直す。5 つ目の引数があれば、その名前を含む素材だけ。
            Particles.ParticleSystems.Write(Source,[.. Packages(".niagara.json").Where(Item=>Args.Length<5||Item.Contains(Args[4],StringComparison.Ordinal))]);
            return 0;
        }
        if(Filter=="形"){
            Console.WriteLine($"形 {Convert.CopyModels()} 個を写し直した");
            return 0;
        }
        var Chosen=Levels.Where(Item=>Array.Exists(Filter.Split('|'),Name=>Item.Contains(Name,StringComparison.Ordinal))).ToList();
        HashSet<string>? Only=null;
        if(Args.Length>4&&Args[4]=="使う分だけ"){
            Only=Reach.From(Source,Chosen,Levels.ToHashSet(StringComparer.Ordinal));
            Console.WriteLine($"{Clock.Elapsed.TotalSeconds,6:0.0} 秒　たどって着いた素材 {Only.Count} 個");
        }
        bool Wanted(string Package)=>Only is null||Only.Contains(Package);
        var Code=new Code.Conversion(Source,Wanted);
        Convert.Figures=Code;
        if(Filter=="図"){
            Code.Write([],[]);
            new Sounds(Source).Write(Packages(".t3d"));
            new Sequences(Source).Write(Packages(".t3d"));
            Report(Source,[],Code);
            return 0;
        }
        var Blueprints=new Blueprints(Source,Convert,Code,Materials);
        var Sequences=new Sequences(Source);
        var Maps=new Maps(Source,Convert,Blueprints,new Templates(Source),Code,Sequences);
        var Added=new Added(Source,Convert);
        var Views=new List<Maps.View>();
        foreach(var Package in Chosen){
            Views.Add(Maps.Write(Package));
            Console.WriteLine($"{Clock.Elapsed.TotalSeconds,6:0.0} 秒　{Views[^1].Name}（物 {Views[^1].Actors} 個）");
        }
        // C# は全部の Blueprint を直すので、生み出す相手の場面も全部そろえる。
        foreach(var Package in Parts.Where(Wanted).Union(Code.Scenes,StringComparer.Ordinal)){ Blueprints.Find(Package); }
        foreach(var Item in Blueprints.All.ToArray()){ Blueprints.Write(Item); }
        Blueprints.Screens.Write();
        foreach(var Package in Packages(".templates.json").Where(Wanted)){ Added.Write(Package); }
        List<string> Systems=[];
        if(!EffectScenes.IsWanted){ Systems=[.. Packages(".niagara.json").Where(Wanted)]; }
        foreach(var Package in Systems){ Added.Particles(Package); }
        if(Environment.GetEnvironmentVariable("UE_NO_CODE") is null){
            if(Only is not null){ Differences.Clean(Source,"場面","部品","ひな形"); }
            Code.Write(Blueprints.All.ToDictionary(static Item=>Item.Package,static Item=>Item.Scene,StringComparer.Ordinal),Added.Scenes);
        }
        IReadOnlyCollection<string> Effects=[];
        if(Filter.Length==0||Only is not null||Filter is "Game" or "粒子"){
            // 計算の文が書き出してある素材は、UE と同じ計算にする。文を持たない古い素材（Cascade）は、エンジンの粒子の値で近づける。
            Effects=Particles.ParticleSystems.Write(Source,Systems);
            var Old=new Niagara(Source,Convert);
            foreach(var Package in Packages(".t3d").Where(Wanted).Except(Systems,StringComparer.Ordinal).Where(Item=>Niagara.Is(Source.File(Item,".t3d")))){ Old.Write(Package); }
            Old.WriteTable();
            Console.WriteLine($"{Clock.Elapsed.TotalSeconds,6:0.0} 秒　粒子 {Systems.Count} 個、古い粒子 {Old.Scenes.Count} 個");
        }
        var Table=new AssetTable(Source,Materials,Convert);
        var Motions=new Motions(Source);
        Motions.Write(Packages(".anim.json"),Packages(".t3d"));
        var Sounds=new Sounds(Source);
        Sounds.Write(Packages(".t3d"));
        Console.WriteLine($"{Clock.Elapsed.TotalSeconds,6:0.0} 秒　音の図 {Sounds.Count} 個");
        Sequences.Write(Packages(".t3d"));
        Console.WriteLine($"{Clock.Elapsed.TotalSeconds,6:0.0} 秒　時間割 {Sequences.Count} 個");
        Table.Import(Code.Assets.Concat(Motions.Used).Concat(Sounds.Used).Concat(Sequences.Used).Concat(Effects).Distinct(StringComparer.Ordinal));
        foreach(var Package in Code.Drawn){ Materials.MarkCanvas(Package); }
        Table.Write();
        WriteList(Source,Views);
        Materials.Finish();
        Report(Source,Views,Code);
        return 0;
    }
    private static void Report(Source Source,List<Maps.View> Views,Code.Conversion? Code){
        static JsonObject Rows(SortedDictionary<string,int> Values)=>new(Values.OrderByDescending(static Item=>Item.Value).Select(static Item=>new KeyValuePair<string,JsonNode?>(Item.Key,Item.Value)));
        static void Show(string Title,SortedDictionary<string,int> Values){
            Console.WriteLine($"{Title} {Values.Count} 種類、{Values.Values.Sum()} 個");
            foreach(var (What,Count) in Values.OrderByDescending(static Item=>Item.Value).Take(20)){ Console.WriteLine($"  {Count,5}  {What}"); }
        }
        var Record=new JsonObject{ ["マップ"]=Views.Count,["直せなかった物"]=Rows(Source.Missing) };
        Console.WriteLine($"マップ {Views.Count} 個");
        Show("直せなかった物",Source.Missing);
        if(Code is not null){
            Record["C# にした Blueprint"]=Code.Count;
            Record["用意していない関数など"]=Rows(Code.Lacking);
            Record["用意していない関数の形"]=new JsonObject(Code.Shapes.Select(static Item=>new KeyValuePair<string,JsonNode?>(Item.Key,Item.Value)));
            Console.WriteLine($"C# にした Blueprint {Code.Count} 個");
            Show("用意していない関数など",Code.Lacking);
        }
        UnrealImport.Source.Write(Path.Combine(Source.Game,"取り込みの記録.json"),Record);
    }
    /// <summary>マップの一覧。ゲームが、名前と始めの場所から場面を選ぶ。</summary>
    private static void WriteList(Source Source,List<Maps.View> Views){
        var Text=new StringBuilder();
        Text.Append("// tools/UnrealImport が作った。手で直さない。\nnamespace ").Append(Source.Root).Append(";\ninternal static partial class マップの一覧{\n    internal static readonly マップ[] 全部=[\n");
        foreach(var View in Views){
            // 体の中心から目までは 64cm。
            var (Position,_,_)=(View.Start with { Z=View.Start.Z+64 }).ToEngine();
            // UE の向きの 0 度は +R、エンジンは +F。
            var Yaw=Math.Atan2(2*(View.Start.Qw*View.Start.Qz+View.Start.Qx*View.Start.Qy),1-2*(View.Start.Qy*View.Start.Qy+View.Start.Qz*View.Start.Qz))*180/Math.PI+90;
            Text.Append(System.Globalization.CultureInfo.InvariantCulture,$"        new(\"{View.Name}\",\"{View.Package}\",static Spawner=>Spawner.Spawn<{View.Scene}>(default),new({Position[0]:0.###}f,{Position[1]:0.###}f,{Position[2]:0.###}f),{Yaw:0.##}f),\n");
        }
        Text.Append("    ];\n}\n");
        UnrealImport.Source.Write(Path.Combine(Source.Game,"画面","マップの一覧.g.cs"),Text.ToString());
    }
}
