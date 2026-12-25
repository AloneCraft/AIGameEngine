using System.Numerics;
using System.Reflection;
using System.Text.Json;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Recipes.Cook;

/// <summary>
/// <c>.cgerecipe</c>（JSON）の中身。
/// <code>
/// {"recipe":"Rock","seed":3,"settings":{"Size":2.5,"Color":[0.4,0.4,0.4]}}
/// {"recipe":"Flag","seed":1,"seconds":4,"framesPerSecond":30,"blend":0.5,"tolerance":0.002}
/// {"recipe":"SmokePictures","seed":1,"seconds":2,"frames":32,"columns":8,"size":128,"blend":0.5}
/// </code>
/// </summary>
internal sealed class RecipeFile {
    /// <summary>計算を進める間隔。ゲームの固定ティックと同じ。</summary>
    internal const float Step=1f/60f;
    internal string Name { get; private init; }="";
    private string Recipe { get; init; }="";
    private uint Seed { get; init; }=1u;
    /// <summary>動きと絵の長さ（秒）。</summary>
    internal float Seconds { get; private init; }=2f;
    /// <summary>動きを記録する、1 秒のコマ数。</summary>
    internal int FramesPerSecond { get; private init; }=30;
    /// <summary>終わりと始めを混ぜてつなぐ長さ（秒）。0 なら、つながない。</summary>
    internal float Blend { get; private init; }
    /// <summary>再生した点が、元の場所からずれてよい幅（m）。</summary>
    internal float Tolerance { get; private init; }=0.002f;
    /// <summary>絵のコマの数、横に並べる数、1 コマの 1 辺の点の数。</summary>
    internal int Frames { get; private init; }=32;
    internal int Columns { get; private init; }=8;
    internal int Size { get; private init; }=128;
    private IReadOnlyDictionary<string,JsonElement>Settings { get; init; }=new Dictionary<string,JsonElement>();

    internal EffectRandom Random()=>new(this.Seed,0u);

    internal static RecipeFile Read(string FilePath){
        try{
            using var Document=JsonDocument.Parse(File.ReadAllText(FilePath),new(){ AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip });
            var Root=Document.RootElement;
            if(Root.ValueKind!=JsonValueKind.Object){ throw new RecipeException("error RCP001: The file is not a JSON object."); }
            Dictionary<string,JsonElement>Members=[];
            foreach(var Member in Root.EnumerateObject()){ Members[Member.Name]=Member.Value.Clone(); }
            T Take<T>(string Name,T Otherwise,Func<JsonElement,T>Get,Func<T,bool>IsRight,string Rule){
                if(!Members.Remove(Name,out var Value)){ return Otherwise; }
                T Result;
                try{ Result=Get(Value); }catch(Exception Error) when(Error is InvalidOperationException or FormatException){ throw new RecipeException($"error RCP001: '{Name}' must be {Rule}."); }
                if(!IsRight(Result)){ throw new RecipeException($"error RCP001: '{Name}' must be {Rule}."); }
                return Result;
            }
            float Number(string Name,float Otherwise,Func<float,bool>IsRight,string Rule)=>Take(Name,Otherwise,static Value=>Value.GetSingle(),Value=>float.IsFinite(Value)&&IsRight(Value),Rule);
            int Whole(string Name,int Otherwise,int Least,int Most)=>Take(Name,Otherwise,static Value=>Value.GetInt32(),Value=>Value>=Least&&Value<=Most,$"a whole number from {Least} to {Most}");
            var Result=new RecipeFile{
                Name=Path.GetFileNameWithoutExtension(FilePath),
                Recipe=Take("recipe","",static Value=>Value.GetString()??"",static Value=>Value.Length>0,"the name of a recipe type"),
                Seed=Take("seed",1u,static Value=>Value.GetUInt32(),static _=>true,"a whole number of 0 or more"),
                Seconds=Number("seconds",2f,static Value=>Value is >0f and <=600f,"more than 0 and at most 600"),
                FramesPerSecond=Whole("framesPerSecond",30,1,60),
                Blend=Number("blend",0f,static Value=>Value>=0f,"0 or more"),
                Tolerance=Number("tolerance",0.002f,static Value=>Value>0f,"more than 0"),
                Frames=Whole("frames",32,1,1024),Columns=Whole("columns",8,1,1024),Size=Whole("size",128,1,4096),
                Settings=Take<IReadOnlyDictionary<string,JsonElement>>("settings",new Dictionary<string,JsonElement>(),static Value=>Value.EnumerateObject().ToDictionary(static Item=>Item.Name,static Item=>Item.Value),static _=>true,"an object")
            };
            if(Result.Recipe.Length==0){ throw new RecipeException("error RCP001: 'recipe' must be the name of a recipe type."); }
            if(Result.Blend>Result.Seconds){ throw new RecipeException("error RCP001: 'blend' must not be longer than 'seconds'."); }
            if(Members.Keys.Where(static Name=>Name!="$schema").Order(StringComparer.Ordinal).FirstOrDefault() is { } Unknown){ throw new RecipeException($"error RCP001: '{Unknown}' is not a member of a recipe file."); }
            return Result;
        }catch(JsonException Error){
            throw new RecipeException($"error RCP001: The file is not readable JSON: {Error.Message}");
        }
    }

    /// <summary>型を探して作り、設定をフィールドに入れる。</summary>
    internal object Create(RecipeSource Source){
        var Type=Source.Find(this.Recipe);
        var Result=Activator.CreateInstance(Type)!;
        foreach(var (Name,Value) in this.Settings){
            var Field=Type.GetField(Name,BindingFlags.Instance|BindingFlags.Public)??throw new RecipeException($"error RCP004: {Type.Name} has no public field '{Name}' (it has: {string.Join(", ",Type.GetFields(BindingFlags.Instance|BindingFlags.Public).Select(static Item=>Item.Name))}).");
            try{
                Field.SetValue(Result,ValueOf(Value,Field.FieldType));
            }catch(Exception Error) when(Error is InvalidOperationException or FormatException or ArgumentException or OverflowException){
                throw new RecipeException($"error RCP004: '{Name}' of {Type.Name} needs a {Field.FieldType.Name}.");
            }
        }
        return Result;
    }
    private static object ValueOf(JsonElement Value,Type Type){
        float[]Numbers(int Count){
            var Result=Value.EnumerateArray().Select(static Item=>Item.GetSingle()).ToArray();
            if(Result.Length!=Count){ throw new FormatException(); }
            return Result;
        }
        if(Type==typeof(float)){ return Value.GetSingle(); }
        if(Type==typeof(int)){ return Value.GetInt32(); }
        if(Type==typeof(uint)){ return Value.GetUInt32(); }
        if(Type==typeof(bool)){ return Value.GetBoolean(); }
        if(Type==typeof(string)){ return Value.GetString()??""; }
        if(Type==typeof(Vector2)){ return new Vector2(Numbers(2)); }
        if(Type==typeof(Vector3)){ return new Vector3(Numbers(3)); }
        if(Type.IsEnum){ return Enum.Parse(Type,Value.GetString()??""); }
        throw new FormatException();
    }
}
