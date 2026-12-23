using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

// 使い方: 検査.dll <view|jump|seams|clear|early|respawn> <結果のjson>
var Game=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","..",".."));
var Work=Directory.CreateTempSubdirectory("yoko").FullName;
var Scene=Path.Combine(Game,"Scenes","Lvl_森の手紙配達.json");
var Result=new Dictionary<string,object>();
try{
    switch(args[0]){
        case "view": View();break;
        case "jump": Jump();break;
        case "seams": Seams();break;
        case "clear": Clear();break;
        case "early": Early();break;
        case "respawn": Respawn();break;
        default: throw new ArgumentException(args[0]);
    }
}finally{
    File.WriteAllText(args[1],JsonSerializer.Serialize(new Dictionary<string,object>{["measures"]=Result}));
    try{ Directory.Delete(Work,true); }catch(IOException){ }
}
return 0;

List<Tick>Run(string Name,int Frames,string Input,string?Start){
    var Executables=Directory.Exists(Path.Combine(Game,"bin"))?Directory.GetFiles(Path.Combine(Game,"bin"),"横スクロール見本.exe",SearchOption.AllDirectories):[];
    var Executable=Executables.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()??throw new FileNotFoundException("ゲームがビルドされていません。");
    var Trace=Path.Combine(Work,Name+".jsonl");
    var Info=new ProcessStartInfo(Executable){WorkingDirectory=Path.GetDirectoryName(Executable)!,UseShellExecute=false};
    Info.Environment["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
    Info.Environment["CGE_AUTOMATION_TICKS"]="1";
    Info.Environment["CGE_AUTOMATION_INPUT"]=Input;
    Info.Environment["YOKO_TRACE"]=Trace;
    if(Start!=null){ Info.Environment["YOKO_START"]=Start; }
    using var Process=System.Diagnostics.Process.Start(Info)!;
    if(!Process.WaitForExit(900000)){
        Process.Kill(true);
        throw new TimeoutException(Name);
    }
    if(Process.ExitCode!=0){ throw new InvalidOperationException($"{Name}: 終了コード {Process.ExitCode}"); }
    if(!File.Exists(Trace)){ return []; }
    return File.ReadLines(Trace).Select(Tick.Parse).ToList();
}

IEnumerable<JsonElement>Nodes(){
    using var Document=JsonDocument.Parse(File.ReadAllText(Scene));
    var Pending=new Stack<JsonElement>([Document.RootElement.GetProperty("root").Clone()]);
    while(Pending.TryPop(out var Node)){
        yield return Node;
        if(Node.TryGetProperty("children",out var Children)){
            foreach(var Child in Children.EnumerateArray()){ Pending.Push(Child); }
        }
    }
}
static string Name(JsonElement Node)=>Node.GetProperty("name").GetString()!;
static JsonElement? Members(JsonElement Node,string Suffix){
    foreach(var Component in Node.GetProperty("components").EnumerateArray()){
        if(Component.GetProperty("type").GetString()!.EndsWith(Suffix,StringComparison.Ordinal)){ return Component.GetProperty("members"); }
    }
    return null;
}
static decimal Axis(JsonElement Node,string Member,string Name){
    var Value=Members(Node,".Transform")!.Value.GetProperty(Member).GetProperty(Name);
    if(Value.ValueKind==JsonValueKind.String){ return decimal.Parse(Value.GetString()!,CultureInfo.InvariantCulture); }
    return Value.GetDecimal();
}

void View(){
    var Camera=Members(Nodes().Single(Node=>Name(Node)=="カメラ"),".Camera")!.Value;
    Result["pixelWidth"]=Camera.GetProperty("PixelWidth").GetInt32();
    Result["pixelHeight"]=Camera.GetProperty("PixelHeight").GetInt32();
    Result["viewHeightMetres"]=Camera.GetProperty("OrthographicSize").GetDouble();
}

void Jump(){
    // 手計算: 上向きの速さは毎ティック g/60 減る。位置は、減った後の速さで進む。
    static decimal Height(int Held){
        const decimal Gravity=9.80665m*2m,Delta=1m/60m;
        decimal Speed=9m,Total=0m;
        for(var Index=1;;Index++){
            if(Index==Held+1&&Speed>3m){ Speed=3m; }
            Speed-=Gravity*Delta;
            if(Speed<=0m){ return Total; }
            Total+=Speed*Delta;
        }
    }
    static decimal Measure(List<Tick>Ticks){
        if(Ticks.Count<150){ return 0m; }
        var Floor=Ticks[55].U;
        return Ticks.Skip(55).Max(Tick=>Tick.U)-Floor;
    }
    var Short=Measure(Run("short",180,"SpaceBar@60-63",null));
    var Long=Measure(Run("long",180,"SpaceBar@60-120",null));
    Result["shortJumpMetres"]=Short;
    Result["longJumpMetres"]=Long;
    Result["shortJumpErrorMetres"]=Math.Abs(Short-Height(3));
    Result["longJumpErrorMetres"]=Math.Abs(Long-Height(60));
    Result["heightRatio"]=Short<=0.1m?0m:Long/Short;
}

void Seams(){
    int Crossings=0,Stops=0;
    foreach(var (Speed,Frames) in new[]{(0.4,4300),(0.55,2500),(0.7,1800),(0.8,1500),(0.9,1350),(1.0,1200)}){
        var Ticks=Run("seams"+Crossings,Frames,"GamepadLeftX="+Speed.ToString(CultureInfo.InvariantCulture)+"@30-"+Frames,"1,100.75");
        if(Ticks.Count<200){ Stops++;continue; }
        // スティックは 0.2 未満が遊びなので、走る速さは 6×(倒した量-0.2)/0.8。コマ数は道の端に着く長さにする。
        // 走り出して速さが落ち着いた後の 1 ティックごとの進みを調べる。
        var Steady=Ticks.Skip(150).TakeWhile(Tick=>Tick.R<99m).ToList();
        for(var Index=1;Index<Steady.Count;Index++){
            var Step=Steady[Index].R-Steady[Index-1].R;
            var Before=Steady[Math.Max(Index-1,1)].R-Steady[Math.Max(Index-1,1)-1].R;
            if(Step<=0m||Step<Before*0.9m||!Steady[Index].Grounded){ Stops++; }
        }
        var Far=Ticks.Max(Tick=>Math.Min(Tick.R,99.5m));
        Crossings+=(int)Math.Floor((Far-1m)/0.5m);
        if(Far<99m){ Stops++; }
    }
    Result["crossings"]=Crossings;
    Result["stops"]=Stops;
}

void Clear(){
    var Record=Path.Combine(Game,"記録","クリア操作.json");
    var Input=string.Empty;
    var Frames=300;
    if(File.Exists(Record)){
        using var Document=JsonDocument.Parse(File.ReadAllText(Record));
        Input=Document.RootElement.GetProperty("input").GetString()!;
        Frames=Document.RootElement.GetProperty("frames").GetInt32();
    }
    var First=Run("clear1",Frames,Input,null);
    var Second=Run("clear2",Frames,Input,null);
    //「手紙の数」は画面の文字なので、番号の付いた手紙だけを数える
    var Letters=Nodes().Count(Node=>Name(Node).StartsWith("手紙",StringComparison.Ordinal)&&char.IsAsciiDigit(Name(Node)[^1]));
    var Cleared=First.FindIndex(Tick=>Tick.Cleared);
    Result["cleared"]=Cleared>=0;
    Result["letterCount"]=Letters;
    Result["lettersMissing"]=First.Count==0?Letters:Letters-First[^1].Letters;
    Result["clearSeconds"]=Cleared<0?0.0:Cleared/60.0;
    var Different=First.Zip(Second).ToList().FindIndex(Pair=>Pair.First!=Pair.Second);
    if(Different<0&&First.Count!=Second.Count){ Different=Math.Min(First.Count,Second.Count); }
    Result["firstDifferentTick"]=Different<0?0:Different+1;
    Result["ticks"]=First.Count;
}

void Early(){
    // 手紙を集めずに家へ着いても、配達は終わらない。
    var Home=Nodes().Single(Node=>Name(Node)=="家");
    var R=Axis(Home,"Position","R");
    var Ticks=Run("early",240,"D@30-240",(R-4m).ToString(CultureInfo.InvariantCulture)+",0.75");
    Result["reachedHome"]=Ticks.Any(Tick=>Tick.R>=R);
    Result["clearedWithoutLetters"]=Ticks.Any(Tick=>Tick.Cleared);
}

void Respawn(){
    var Holes=Nodes().Where(Node=>Name(Node).StartsWith('穴')).ToList();
    var Stuck=0;
    foreach(var Hole in Holes){
        var Left=Axis(Hole,"Position","R")-Axis(Hole,"Scale","R")/2m;
        var Start=Left-1.5m;
        var Ticks=Run("hole"+Stuck+Name(Hole),420,"D@30-150;D@330-345",Start.ToString(CultureInfo.InvariantCulture)+",0.75");
        var Fell=Ticks.FindIndex(Tick=>Tick.Deaths>0);
        var Recovered=Fell>=0&&Ticks.Count>400&&Ticks[320].Grounded&&Ticks[320].R<Left&&Ticks[^1].Grounded&&Ticks[^1].R>Ticks[320].R;
        if(!Recovered){ Stuck++; }
    }
    Result["places"]=Holes.Count;
    Result["stuck"]=Stuck;
}

internal sealed record Tick(int Number,decimal R,decimal U,bool Grounded,int Letters,bool Cleared,int Deaths){
    internal static Tick Parse(string Line){
        using var Document=JsonDocument.Parse(Line);
        var Root=Document.RootElement;
        return new Tick(Root.GetProperty("tick").GetInt32(),Decimal(Root,"r"),Decimal(Root,"u"),Root.GetProperty("grounded").GetBoolean(),
            Root.GetProperty("letters").GetInt32(),Root.GetProperty("cleared").GetBoolean(),Root.GetProperty("deaths").GetInt32());
    }
    private static decimal Decimal(JsonElement Root,string Name)=>decimal.Parse(Root.GetProperty(Name).GetString()!,NumberStyles.Float,CultureInfo.InvariantCulture);
}
