using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
namespace AIGameEngine.Maps;
/// <summary>向き。歩きと出入口の行き先で使う。</summary>
public enum GridDirection:byte{
    /// <name ja="下" en="Down" es="Abajo" zh="下" ko="아래"/>
    Down,
    /// <name ja="上" en="Up" es="Arriba" zh="上" ko="위"/>
    Up,
    /// <name ja="左" en="Left" es="Izquierda" zh="左" ko="왼쪽"/>
    Left,
    /// <name ja="右" en="Right" es="Derecha" zh="右" ko="오른쪽"/>
    Right,
}
/// <summary>
/// イベントの種類。<see cref="Talk"/> は決定で話す、<see cref="Chest"/> は決定で開ける、<see cref="Exit"/> は踏むと移る、
/// <see cref="Marker"/> はゲームが <see cref="TileMapEvent.Tag"/> を見て扱う。
/// </summary>
public enum TileMapEventKind:byte{Talk,Chest,Exit,Marker}
/// <summary>タイルの 1 種類。<see cref="Symbol"/> が地図の 1 文字、<see cref="Index"/> が画像の中の番号（左上が 0、右へ、次の段へ）。</summary>
public sealed record TileSetTile(char Symbol,string Name,int Index,bool Blocked);
/// <summary>タイルの絵と通行の定義（<c>.cgetileset</c>）。</summary>
public sealed class TileSetDocument{
    public const string Schema="cge-tileset/1";
    public const string Extension=".cgetileset";
    public const int MaximumTiles=1024;
    /// <summary>ゲームの Assets からの画像の道（<c>Assets/…png</c>）。</summary>
    public string Image="";
    public int TilePixels=16;
    public int Columns=8;
    public readonly List<TileSetTile>Tiles=[];
    public TileSetTile?Find(char Symbol){
        foreach(var Tile in this.Tiles){
            if(Tile.Symbol==Symbol){return Tile;}
        }
        return null;
    }
    public static TileSetDocument Parse(ReadOnlyMemory<byte>Utf8){
        using var Document=MapJson.Open(Utf8,Schema);
        var Root=Document.RootElement;
        var Result=new TileSetDocument{Image=MapJson.Text(Root,"image"),TilePixels=MapJson.Number(Root,"tilePixels",16),Columns=MapJson.Number(Root,"columns",1)};
        if(Result.TilePixels is <1 or >1024||Result.Columns<1){throw new FormatException("tilePixels and columns must be positive.");}
        foreach(var Item in MapJson.Array(Root,"tiles")){
            var Tile=new TileSetTile(MapJson.Symbol(Item,"symbol"),MapJson.Text(Item,"name"),MapJson.Number(Item,"index",0),MapJson.Flag(Item,"blocked"));
            if(Tile.Index<0){throw new FormatException($"Tile '{Tile.Symbol}' has a negative index.");}
            if(Result.Find(Tile.Symbol) is not null){throw new FormatException($"Tile symbol '{Tile.Symbol}' appears twice.");}
            if(Result.Tiles.Count>=MaximumTiles){throw new FormatException($"A tile set has at most {MaximumTiles} tiles.");}
            Result.Tiles.Add(Tile);
        }
        return Result;
    }
    public byte[]ToBytes()=>MapJson.Write(Writer=>{
        Writer.WriteString("schema",Schema);
        Writer.WriteString("image",this.Image);
        Writer.WriteNumber("tilePixels",this.TilePixels);
        Writer.WriteNumber("columns",this.Columns);
        Writer.WriteStartArray("tiles");
        foreach(var Tile in this.Tiles){
            Writer.WriteStartObject();
            Writer.WriteString("symbol",Tile.Symbol.ToString());
            Writer.WriteString("name",Tile.Name);
            Writer.WriteNumber("index",Tile.Index);
            Writer.WriteBoolean("blocked",Tile.Blocked);
            Writer.WriteEndObject();
        }
        Writer.WriteEndArray();
    });
}
/// <summary>地図の 1 マスに置く出来事。</summary>
public sealed record TileMapEvent{
    public string Id{get;init;}="";
    public string Name{get;init;}="";
    public int X{get;init;}
    public int Y{get;init;}
    public TileMapEventKind Kind{get;init;}
    /// <summary>このマスに重ねて描くタイル。<c>'\0'</c> なら何も重ねない。</summary>
    public char Tile{get;init;}
    /// <summary>歩いて入れない。</summary>
    public bool Solid{get;init;}
    /// <summary>話す言葉。1 つが 1 つの窓。</summary>
    public IReadOnlyList<string>Text{get;init;}=[];
    /// <summary>出入口の行き先の地図の名前（拡張子なし）。</summary>
    public string ToMap{get;init;}="";
    public int ToX{get;init;}
    public int ToY{get;init;}
    public GridDirection ToFacing{get;init;}
    /// <summary>ゲームが読む自由な印（店の種類、箱の中身など）。</summary>
    public string Tag{get;init;}="";
}
/// <summary>
/// マス目の地図（<c>.cgemap</c>）。<see cref="Rows"/> は上の段が先で、1 文字が 1 マス。通れるかは、タイルの定義を
/// マスごとの指定（<see cref="Blocked"/>）で上書きし、さらに <see cref="TileMapEvent.Solid"/> を加えて決める。
/// </summary>
public sealed class TileMapDocument{
    public const string Schema="cge-map/1";
    public const string Extension=".cgemap";
    public const int MaximumSize=1024;
    /// <summary>通行の指定。タイルの定義に従う。</summary>
    public const char Default='.';
    /// <summary>通行の指定。通れない。</summary>
    public const char Closed='#';
    /// <summary>通行の指定。通れる。</summary>
    public const char Open='o';
    public string Name="";
    /// <summary>ゲームの Assets からのタイル定義の道。</summary>
    public string TileSet="";
    /// <summary>地図の外に描くタイル。</summary>
    public char Outside=' ';
    public char[][]Rows=[];
    public char[][]Blocked=[];
    public readonly List<TileMapEvent>Events=[];
    public int Width=>this.Rows.Length==0?0:this.Rows[0].Length;
    public int Height=>this.Rows.Length;
    public bool Contains(int X,int Y)=>X>=0&&Y>=0&&Y<this.Height&&X<this.Width;
    /// <summary>描くタイル。地図の外は <see cref="Outside"/>。</summary>
    public char At(int X,int Y)=>this.Contains(X,Y)?this.Rows[Y][X]:this.Outside;
    public static TileMapDocument Create(string Name,string TileSet,int Width,int Height,char Fill){
        if(Width is <1 or >MaximumSize||Height is <1 or >MaximumSize){throw new ArgumentOutOfRangeException(nameof(Width),$"A map is 1 to {MaximumSize} cells on each side.");}
        var Result=new TileMapDocument{Name=Name,TileSet=TileSet,Outside=Fill,Rows=new char[Height][],Blocked=new char[Height][]};
        for(var Row=0;Row<Height;Row++){
            Result.Rows[Row]=new string(Fill,Width).ToCharArray();
            Result.Blocked[Row]=new string(Default,Width).ToCharArray();
        }
        return Result;
    }
    public TileMapEvent?EventAt(int X,int Y){
        foreach(var Event in this.Events){
            if(Event.X==X&&Event.Y==Y){return Event;}
        }
        return null;
    }
    /// <summary>歩いて入れないか。地図の外は常に入れない。</summary>
    public bool IsBlocked(int X,int Y,TileSetDocument Tiles){
        ArgumentNullException.ThrowIfNull(Tiles);
        if(!this.Contains(X,Y)){return true;}
        foreach(var Event in this.Events){
            if(Event.X==X&&Event.Y==Y&&Event.Solid){return true;}
        }
        return this.Blocked[Y][X] switch{Closed=>true,Open=>false,_=>Tiles.Find(this.Rows[Y][X])?.Blocked??false};
    }
    /// <summary>そのまま描く段の並び（<c>/</c> 区切り）。イベントのタイルは重ねない。</summary>
    public string Joined()=>string.Join('/',this.Rows.Select(static Row=>new string(Row)));
    public static TileMapDocument Parse(ReadOnlyMemory<byte>Utf8){
        using var Document=MapJson.Open(Utf8,Schema);
        var Root=Document.RootElement;
        var Result=new TileMapDocument{Name=MapJson.Text(Root,"name"),TileSet=MapJson.Text(Root,"tileset"),Outside=MapJson.Symbol(Root,"outside")};
        Result.Rows=[.. MapJson.Array(Root,"rows").Select(static Row=>(Row.GetString()??"").ToCharArray())];
        if(Result.Height is <1 or >MaximumSize||Result.Width is <1 or >MaximumSize||Result.Rows.Any(Row=>Row.Length!=Result.Width)){
            throw new FormatException($"rows must be 1 to {MaximumSize} strings of the same length.");
        }
        Result.Blocked=[.. MapJson.Array(Root,"blocked").Select(static Row=>(Row.GetString()??"").ToCharArray())];
        if(Result.Blocked.Length==0){Result.Blocked=[.. Result.Rows.Select(static Row=>new string(Default,Row.Length).ToCharArray())];}
        if(Result.Blocked.Length!=Result.Height||Result.Blocked.Any(Row=>Row.Length!=Result.Width||Row.Any(static Mark=>Mark is not (Default or Closed or Open)))){
            throw new FormatException("blocked must match the size of rows and use only '.', '#' and 'o'.");
        }
        foreach(var Item in MapJson.Array(Root,"events")){
            var Kind=MapJson.Text(Item,"kind");
            if(!Enum.TryParse<TileMapEventKind>(Kind,true,out var Parsed)||!Enum.IsDefined(Parsed)){throw new FormatException($"Unknown event kind '{Kind}'.");}
            var Facing=MapJson.Text(Item,"toFacing");
            var Event=new TileMapEvent{
                Id=MapJson.Text(Item,"id"),Name=MapJson.Text(Item,"name"),X=MapJson.Number(Item,"x",-1),Y=MapJson.Number(Item,"y",-1),Kind=Parsed,
                Tile=MapJson.Text(Item,"tile") is {Length:>0}Tile?Tile[0]:'\0',Solid=MapJson.Flag(Item,"solid"),
                Text=[.. MapJson.Array(Item,"text").Select(static Line=>Line.GetString()??"")],
                ToMap=MapJson.Text(Item,"toMap"),ToX=MapJson.Number(Item,"toX",0),ToY=MapJson.Number(Item,"toY",0),
                ToFacing=Enum.TryParse<GridDirection>(Facing,true,out var Direction)?Direction:GridDirection.Down,Tag=MapJson.Text(Item,"tag"),
            };
            if(Event.Id.Length==0||Result.Events.Exists(Other=>Other.Id==Event.Id)){throw new FormatException("Every event needs a unique id.");}
            if(!Result.Contains(Event.X,Event.Y)){throw new FormatException($"Event '{Event.Id}' is outside the map.");}
            Result.Events.Add(Event);
        }
        return Result;
    }
    public byte[]ToBytes()=>MapJson.Write(Writer=>{
        Writer.WriteString("schema",Schema);
        Writer.WriteString("name",this.Name);
        Writer.WriteString("tileset",this.TileSet);
        Writer.WriteString("outside",this.Outside.ToString());
        Writer.WriteStartArray("rows");
        foreach(var Row in this.Rows){Writer.WriteStringValue(Row);}
        Writer.WriteEndArray();
        Writer.WriteStartArray("blocked");
        foreach(var Row in this.Blocked){Writer.WriteStringValue(Row);}
        Writer.WriteEndArray();
        Writer.WriteStartArray("events");
        foreach(var Event in this.Events){
            Writer.WriteStartObject();
            Writer.WriteString("id",Event.Id);
            Writer.WriteString("kind",Event.Kind.ToString());
            Writer.WriteString("name",Event.Name);
            Writer.WriteNumber("x",Event.X);
            Writer.WriteNumber("y",Event.Y);
            if(Event.Tile!='\0'){Writer.WriteString("tile",Event.Tile.ToString());}
            if(Event.Solid){Writer.WriteBoolean("solid",true);}
            if(Event.Text.Count>0){
                Writer.WriteStartArray("text");
                foreach(var Line in Event.Text){Writer.WriteStringValue(Line);}
                Writer.WriteEndArray();
            }
            if(Event.Kind==TileMapEventKind.Exit){
                Writer.WriteString("toMap",Event.ToMap);
                Writer.WriteNumber("toX",Event.ToX);
                Writer.WriteNumber("toY",Event.ToY);
                Writer.WriteString("toFacing",Event.ToFacing.ToString());
            }
            if(Event.Tag.Length>0){Writer.WriteString("tag",Event.Tag);}
            Writer.WriteEndObject();
        }
        Writer.WriteEndArray();
    });
}
/// <summary>読み書きの共通処理。反射を使わないので、切り詰めた配布物でも動く。</summary>
internal static class MapJson{
    internal static JsonDocument Open(ReadOnlyMemory<byte>Utf8,string Schema){
        if(Utf8.Span.StartsWith(Encoding.UTF8.Preamble)){Utf8=Utf8[Encoding.UTF8.Preamble.Length..];}
        JsonDocument Document;
        try{
            Document=JsonDocument.Parse(Utf8);
        }catch(JsonException Error){
            throw new FormatException(Error.Message,Error);
        }
        if(Document.RootElement.ValueKind!=JsonValueKind.Object||Text(Document.RootElement,"schema")!=Schema){
            Document.Dispose();
            throw new FormatException($"The file is not {Schema}.");
        }
        return Document;
    }
    internal static string Text(JsonElement Owner,string Name)=>Owner.TryGetProperty(Name,out var Value)&&Value.ValueKind==JsonValueKind.String?Value.GetString()!:"";
    internal static char Symbol(JsonElement Owner,string Name){
        var Value=Text(Owner,Name);
        if(Value.Length!=1){throw new FormatException($"{Name} must be one character.");}
        return Value[0];
    }
    internal static int Number(JsonElement Owner,string Name,int Fallback)=>Owner.TryGetProperty(Name,out var Value)&&Value.ValueKind==JsonValueKind.Number&&Value.TryGetInt32(out var Result)?Result:Fallback;
    internal static bool Flag(JsonElement Owner,string Name)=>Owner.TryGetProperty(Name,out var Value)&&Value.ValueKind==JsonValueKind.True;
    internal static JsonElement[]Array(JsonElement Owner,string Name)=>Owner.TryGetProperty(Name,out var Value)&&Value.ValueKind==JsonValueKind.Array?[.. Value.EnumerateArray()]:[];
    internal static byte[]Write(Action<Utf8JsonWriter>Body){
        using var Stream=new MemoryStream();
        using(var Writer=new Utf8JsonWriter(Stream,new JsonWriterOptions{Indented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,NewLine="\n"})){
            Writer.WriteStartObject();
            Body(Writer);
            Writer.WriteEndObject();
        }
        Stream.WriteByte((byte)'\n');
        return Stream.ToArray();
    }
}
