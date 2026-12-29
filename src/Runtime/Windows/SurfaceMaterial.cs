using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
using CSharpGameEngine.Graphics.D3D12;
#endif
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.ShaderArtifacts;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>表面を、奥の絵とどう重ねるか。</summary>
public enum SurfaceBlend {
    /// <summary>不透明。</summary>
    Opaque,
    /// <summary>色の画像の透明な所を抜く。影も抜ける。</summary>
    Masked,
    /// <summary>奥が透ける。影は落とさず、周りも照らさない。</summary>
    Translucent,
    /// <summary>物の形の代わりに、物を包む箱の中にある表面へ絵を貼る。箱の +U の側から下へ向けて写す。基本形状の Cube に付けて使う。</summary>
    Decal,
}
/// <summary>
/// 描く物の表面の性質。基本形状にも、読み込んだメッシュや骨のあるメッシュにも付けられ、元の材質の代わりに使う。
/// 値はいつ変えてもよく、次のフレームから見た目が変わる。画像は PNG などの素材のパスで、空なら使わない。
/// <c>capture:名前</c> と書くと、その名前の <see cref="SceneCapture"/> が描いた絵になる。
/// 部品を外しても、元の材質には戻らない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,2)]
public struct SurfaceMaterial() {
    public SurfaceBlend Blend=SurfaceBlend.Opaque;
    /// <summary>裏からも見えるか。無効なら、裏を向いた面を描かない。</summary>
    public bool TwoSided=false;
    /// <summary>表面の色（リニア RGB、0〜1）。色の画像があれば掛け合わせる。</summary>
    public float ColorR=0.6f;
    public float ColorG=0.6f;
    public float ColorB=0.6f;
    /// <summary>濃さ（0〜1）。半透明とデカールで使う。</summary>
    public float Opacity=1f;
    public float Roughness=0.6f;
    public float Metallic=0f;
    /// <summary>表面が光る強さ（リニア RGB、cd/m²）。</summary>
    public float EmissiveR=0f;
    public float EmissiveG=0f;
    public float EmissiveB=0f;
    /// <summary>色の画像。透明度は、抜き・半透明・デカールで使う。</summary>
    public string?ColorMap="";
    /// <summary>法線の画像（緑は上向き）。</summary>
    public string?NormalMap="";
    /// <summary>粗さ（緑）と金属らしさ（青）の画像。</summary>
    public string?RoughnessMetallicMap="";
    /// <summary>光る色の画像。</summary>
    public string?EmissiveMap="";
    /// <summary>画像を繰り返す回数と、ずらす量。ずらす量を毎フレーム変えると、模様が流れる。</summary>
    public float TileU=1f;
    public float TileV=1f;
    public float OffsetU=0f;
    public float OffsetV=0f;
    /// <summary>抜くかどうかを決める透明度。これより小さい所を抜く。</summary>
    public float MaskThreshold=0.5f;
    /// <summary>奥の絵が曲がって見える強さ[m]。半透明で使う。</summary>
    public float Refraction=0f;
    /// <summary>高さの画像（明るいほど高い）と、彫り込む深さ[m]。</summary>
    public string?HeightMap="";
    public float HeightDepth=0f;
    /// <summary>上に塗った透明な膜の強さ（0〜1）と、膜の粗さ。車の塗装など。</summary>
    public float ClearCoat=0f;
    public float ClearCoatRoughness=0.05f;
    /// <summary>光が中へ入って明暗の境から回り込む幅（0〜1）と、回り込む光の色。皮膚やろうなど。</summary>
    public float Scattering=0f;
    public float ScatterR=1f;
    public float ScatterG=0.35f;
    public float ScatterB=0.2f;
    /// <summary>2 つ目の層の量（0〜1）。雪・砂ぼこり・こけなど。</summary>
    public float LayerAmount=0f;
    /// <summary>層を上向きの面だけにのせる度合い（0 なら向きを見ない。1 なら横向きの面までのる）。</summary>
    public float LayerSlope=0f;
    /// <summary>層の境のぼかし。</summary>
    public float LayerSoftness=0.1f;
    /// <summary>層がのりやすい所ほど明るい画像。</summary>
    public string?LayerMap="";
    public float LayerR=0.9f;
    public float LayerG=0.92f;
    public float LayerB=0.95f;
    public float LayerRoughness=0.8f;
    public float LayerMetallic=0f;
    /// <summary>影を段で塗り分ける（アニメ調）。使うと、粗さ、金属らしさ、クリアコート、回り込む光は効かない。</summary>
    public bool Toon=false;
    /// <summary>明るい所と影の境目（0〜1）。0 なら光の真横まで明るく、大きいほど影が広がる。</summary>
    public float ToonShadowEdge=0.1f;
    /// <summary>境目のぼかし（0〜1）。小さいほど、くっきり分かれる。</summary>
    public float ToonBlur=0.02f;
    /// <summary>影の色。光の当たった色に掛ける割合（リニア RGB、0〜1）。</summary>
    public float ToonShadowR=0.6f;
    public float ToonShadowG=0.55f;
    public float ToonShadowB=0.65f;
    /// <summary>2 つ目の濃い影の境目（-1〜1）と色。-1 なら使わない。影の境目より小さくする。</summary>
    public float ToonDeepEdge=-1f;
    public float ToonDeepR=0.35f;
    public float ToonDeepG=0.3f;
    public float ToonDeepB=0.4f;
    /// <summary>縁の光の幅（0〜1）と色。幅が 0 なら使わない。</summary>
    public float ToonRimWidth=0f;
    public float ToonRimR=1f;
    public float ToonRimG=1f;
    public float ToonRimB=1f;
    /// <summary>屋根の下のように、光の側へこの距離[m]進んだ辺りにも光が届かない所では、影の色ではなく、環境の光だけの明るさになる。体の厚みより大きくする。</summary>
    public float ToonShadowReach=2f;
    /// <summary>輪郭線の太さ[m]。0 なら引かない。離れるほど、画面では細くなる。半透明とデカールでは引かない。</summary>
    public float OutlineWidth=0f;
    /// <summary>輪郭線の、画面での太さの上限[画素]。</summary>
    public float OutlineMaxPixels=4f;
    /// <summary>輪郭線の色（リニア RGB、0〜1）。届く光に合わせて明るさが変わる。</summary>
    public float OutlineR=0f;
    public float OutlineG=0f;
    public float OutlineB=0f;
    /// <summary>
    /// 表面を求める計算の素材（<c>名前.cgesurface</c>）。あれば、上の値のうち <see cref="TwoSided"/>、<see cref="MaskThreshold"/>、トゥーン、輪郭線のほかは使わず、
    /// 重ね方も計算のファイルで決まる。
    /// </summary>
    public string?Program="";
    /// <summary>
    /// 計算へ渡す値。<c>名前=1,0.5,0;絵の名前=Assets/絵.png</c> のように <c>;</c> で区切る。書かない値は、計算のファイルの既定値になる。
    /// </summary>
    public string?ProgramValues="";
}
public struct SurfaceMaterialRuntime:IRuntimeComponent<SurfaceMaterial> {
    internal bool Applied;
    internal SurfaceMaterial Shown;
    internal int CaptureVersion;
}
/// <summary><see cref="SurfaceMaterial"/> の画像の読み込み。同じパスの画像は 1 度だけ読む。</summary>
[EngineService]
public sealed class SurfaceTextures {
    private readonly Dictionary<string,RenderTextureResource?>Loaded=new(StringComparer.Ordinal);
    private readonly List<string>DiagnosticList=[];
    /// <summary>画像を読めなかった理由。1 つのパスにつき一度だけ記録する。</summary>
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;
    private const string CapturePrefix="capture:";
    private readonly Dictionary<string,SurfaceMaterial?>Surfaces=new(StringComparer.Ordinal);
    /// <summary>材質の素材（<see cref="MeshMaterials"/>）。同じパスは 1 度だけ読む。</summary>
    internal SurfaceMaterial?Surface(string Path){
        if(this.Surfaces.TryGetValue(Path,out var Known)){ return Known; }
        SurfaceMaterial?Read=null;
        try {
            if(GameFiles.Read(Path) is{ }Bytes){ Read=MeshMaterials.Read(Bytes); } else { this.DiagnosticList.Add($"The material '{Path}' was not found."); }
        } catch(Exception Error) when(Error is System.Text.Json.JsonException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The material '{Path}' could not be read: {Error.Message}");
        }
        this.Surfaces.Add(Path,Read);
        return Read;
    }
    /// <summary><see cref="MeshMaterials.Paths"/> の 1 つ分の書き方（素材のパスと、<c>?</c> の後ろの値）を読む。</summary>
    internal SurfaceMaterial?Slot(string Text){
        var Split=Text.IndexOf(MeshMaterials.Override);
        if(Split<0){ return this.Surface(Text); }
        if(this.Surface(Text[..Split]) is not{ }Surface){ return null; }
        // 後に書いた値が優先されるので、素材の値の後ろに足す。
        Surface.ProgramValues=Surface.ProgramValues+";"+Text[(Split+1)..];
        return Surface;
    }
    private readonly Dictionary<string,RenderTextureResource>Captures=new(StringComparer.Ordinal);
    /// <summary>描画先の画像を作るか作り直すたびに増える。材質が、名前から画像を引き直す合図になる。</summary>
    internal int CaptureVersion { get;private set; }
    /// <summary>名前の付いた描画先の画像。大きさが変わったときだけ作り直す。</summary>
    internal RenderTextureResource CaptureTarget(string Name,int Width,int Height){
        if(this.Captures.TryGetValue(Name,out var Known)&&Known.Width==Width&&Known.Height==Height&&!Known.IsHalf){ return Known; }
        return this.AddCapture(Name,RenderTextureResource.CreateRenderTarget(Width,Height));
    }
    /// <summary>材質の計算で描く画像（<see cref="SurfaceCanvases"/>）。名前は <see cref="CaptureTarget"/> と分け合う。</summary>
    internal RenderTextureResource CanvasTarget(string Name,int Width,int Height){
        if(this.Captures.TryGetValue(Name,out var Known)&&Known.Width==Width&&Known.Height==Height&&Known.IsHalf){ return Known; }
        return this.AddCapture(Name,RenderTextureResource.CreateCanvas(Width,Height));
    }
    private RenderTextureResource AddCapture(string Name,RenderTextureResource Created){
        this.Captures[Name]=Created;
        this.CaptureVersion++;
        return Created;
    }
    /// <summary>使えない素材や頼み方を、1 度だけ記録する。</summary>
    internal void Report(string Message){
        if(!this.DiagnosticList.Contains(Message)){ this.DiagnosticList.Add(Message); }
    }
    internal bool UsesCapture(in SurfaceMaterial Value)=>IsCapture(Value.ColorMap)||IsCapture(Value.EmissiveMap)
        ||Value.ProgramValues is{ }Values&&Values.Contains("="+CapturePrefix,StringComparison.Ordinal)
        ||!string.IsNullOrEmpty(Value.Program)&&this.LoadProgram(Value.Program)?.Document.Textures.Any(static Texture=>IsCapture(Texture.Path))==true;
    private readonly Dictionary<string,StageMaterialProgram?>Programs=new(StringComparer.Ordinal);
    /// <summary>翻訳を終えた計算。同じパスは 1 度だけ読む。</summary>
    private StageMaterialProgram?LoadProgram(string Path){
        if(this.Programs.TryGetValue(Path,out var Known)){ return Known; }
        StageMaterialProgram?Read=null;
        try {
            if(GameFiles.Read(Path) is{ }Text&&GameFiles.Read(Path+MaterialProgramDocument.ArtifactSuffix) is{ }Bytes){
                using var Stream=new MemoryStream(Bytes);
                if(ShaderArtifactSerializer.TryRead(Stream,ShaderArtifactTargetKind.MaterialProgram,ShaderArtifactAbi.GetHash(ShaderArtifactTargetKind.MaterialProgram),out var Artifact,out var Error)&&Artifact is not null){
                    Read=new(MaterialProgramDocument.Parse(System.Text.Encoding.UTF8.GetString(Text)),Artifact);
                } else {
                    this.DiagnosticList.Add($"The material program '{Path}' could not be read: {Error}");
                }
            } else {
                this.DiagnosticList.Add($"The material program '{Path}' or its compiled file was not found.");
            }
        } catch(Exception Error) when(Error is InvalidDataException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The material program '{Path}' could not be read: {Error.Message}");
        }
        this.Programs.Add(Path,Read);
        return Read;
    }
    internal StageMaterialProgramInputs?ProgramInputs(in SurfaceMaterial Value){
        if(string.IsNullOrEmpty(Value.Program)||this.LoadProgram(Value.Program) is not{ }Program){ return null; }
        var Document=Program.Document;
        var Values=new Vector4[Document.Values.Count];
        for(var Index=0;Index<Values.Length;Index++){ Values[Index]=ToRow(Document.Values[Index].Default); }
        var Textures=new RenderTextureResource?[Document.Textures.Count];
        var Replaced=new bool[Textures.Length];
        foreach(var Part in (Value.ProgramValues??string.Empty).AsSpan().Split(';')){
            var Entry=Value.ProgramValues.AsSpan()[Part];
            var Split=Entry.IndexOf('=');
            if(Split<0){ continue; }
            var Name=Entry[..Split].Trim();
            var Text=Entry[(Split+1)..].Trim();
            for(var Index=0;Index<Values.Length;Index++){
                if(!Name.SequenceEqual(Document.Values[Index].Name)){ continue; }
                try {
                    Values[Index]=ToRow(MaterialProgramDocument.ReadNumbers(Text.ToString()));
                } catch(InvalidDataException Error){
                    this.Report($"The value '{Name}' of the material program '{Value.Program}' is not usable: {Error.Message}");
                }
            }
            for(var Index=0;Index<Textures.Length;Index++){
                if(!Name.SequenceEqual(Document.Textures[Index].Name)){ continue; }
                Textures[Index]=this.Load(Text.ToString());
                Replaced[Index]=true;
            }
        }
        for(var Index=0;Index<Textures.Length;Index++){
            if(!Replaced[Index]){ Textures[Index]=this.Load(Document.Textures[Index].Path); }
        }
        return new(Program,Values,Textures);
    }
    /// <summary>成分が 1 つだけの値は、4 つの成分すべてに入れる。足りない成分は 0。</summary>
    internal static Vector4 ToRow(float[]Numbers)=>Numbers.Length switch{
        1=>new(Numbers[0]),
        2=>new(Numbers[0],Numbers[1],0f,0f),
        3=>new(Numbers[0],Numbers[1],Numbers[2],0f),
        _=>new(Numbers[0],Numbers[1],Numbers[2],Numbers[3]),
    };
    private static StageSurfaceBlend BlendOf(MaterialProgramBlend Blend)=>Blend switch{
        MaterialProgramBlend.Opaque=>StageSurfaceBlend.Opaque,
        MaterialProgramBlend.Masked=>StageSurfaceBlend.Masked,
        MaterialProgramBlend.Decal=>StageSurfaceBlend.Decal,
        _=>StageSurfaceBlend.Translucent,
    };
    private static bool IsCapture(string?Path)=>Path is not null&&Path.StartsWith(CapturePrefix,StringComparison.Ordinal);
    internal RenderTextureResource?Load(string?Path){
        if(string.IsNullOrEmpty(Path)){ return null; }
        if(IsCapture(Path)){ return this.Captures.GetValueOrDefault(Path[CapturePrefix.Length..]); }
        if(this.Loaded.TryGetValue(Path,out var Known)){ return Known; }
        RenderTextureResource?Texture=null;
        try {
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
            // ADR-0101 段階1：画像をほどく WIC は Windows にしか無い。ほかの機種では、画像なしの表面になる。
            Texture=Decode(Path);
            Texture?.SetReload(()=>Decode(Path));
#endif
            if(Texture is null){ this.DiagnosticList.Add($"The surface image '{Path}' was not found or is not an image."); }
        } catch(Exception Error) when(Error is InvalidDataException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The surface image '{Path}' could not be read: {Error.Message}");
        }
        this.Loaded.Add(Path,Texture);
        return Texture;
    }
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
    private static RenderTextureResource?Decode(string Path){
        if(GameFiles.Read(Path) is not{ }Bytes){ return null; }
        return RenderTextureArtifactAdapter.DecodeOptional(Bytes);
    }
#endif
    internal StageMaterialCreateInfo ToStage(in SurfaceMaterial Value){
        var Created=this.ToStageMaterial(in Value);
        if(Created.Surface is{ Outline:not null,DrawsOutline:false }){
            this.Report($"The outline of a surface (Blend {Value.Blend}, Program '{Value.Program}') is not drawn: translucent surfaces, decals and material programs that move vertices or cut pixels have none.");
        }
        return Created;
    }
    private StageMaterialCreateInfo ToStageMaterial(in SurfaceMaterial Value){
        if(this.ProgramInputs(in Value) is not{ }Inputs){ return this.ToPlainStage(in Value); }
        var Document=Inputs.Program.Document;
        return new(){
            BaseColorFactor=new Vector4(0.5f,0.5f,0.5f,1f),RoughnessFactor=0.6f,MetallicFactor=0f,
            Surface=new StageSurface { Blend=BlendOf(Document.Blend),TwoSided=Value.TwoSided||Document.TwoSided,MaskThreshold=Ratio(Value.MaskThreshold,0.5f),Program=Inputs,
                Toon=ToonOf(in Value),Outline=OutlineOf(in Value) },
        };
    }
    private static StageToon?ToonOf(in SurfaceMaterial Value){
        if(!Value.Toon){ return null; }
        var Edge=Ratio(Value.ToonShadowEdge,0.1f);
        return new(){
            ShadowEdge=Edge,Blur=Ratio(Value.ToonBlur,0.02f),
            ShadowColor=new Vector3(Ratio(Value.ToonShadowR,0.6f),Ratio(Value.ToonShadowG,0.55f),Ratio(Value.ToonShadowB,0.65f)),
            DeepEdge=Math.Clamp(Finite(Value.ToonDeepEdge,-1f),-1f,Edge),DeepColor=new Vector3(Ratio(Value.ToonDeepR,0.35f),Ratio(Value.ToonDeepG,0.3f),Ratio(Value.ToonDeepB,0.4f)),
            RimWidth=Ratio(Value.ToonRimWidth,0f),RimColor=new Vector3(Positive(Value.ToonRimR),Positive(Value.ToonRimG),Positive(Value.ToonRimB)),
            ShadowReach=Positive(Value.ToonShadowReach),
        };
    }
    private static StageOutline?OutlineOf(in SurfaceMaterial Value){
        var Outline=new StageOutline{ WidthMeters=Positive(Value.OutlineWidth),MaximumPixels=Positive(Value.OutlineMaxPixels),Color=new Vector3(Ratio(Value.OutlineR,0f),Ratio(Value.OutlineG,0f),Ratio(Value.OutlineB,0f)) };
        if(Outline.WidthMeters<=0f||Outline.MaximumPixels<=0f){ return null; }
        return Outline;
    }
    private StageMaterialCreateInfo ToPlainStage(in SurfaceMaterial Value)=>new(){
        BaseColorFactor=new Vector4(Ratio(Value.ColorR,0.6f),Ratio(Value.ColorG,0.6f),Ratio(Value.ColorB,0.6f),1f),
        RoughnessFactor=Ratio(Value.Roughness,0.6f),
        MetallicFactor=Ratio(Value.Metallic,0f),
        EmissiveNits=new Vector3(Positive(Value.EmissiveR),Positive(Value.EmissiveG),Positive(Value.EmissiveB)),
        BaseColorTexture=this.Load(Value.ColorMap),
        NormalTexture=this.Load(Value.NormalMap),
        MetallicRoughnessTexture=this.Load(Value.RoughnessMetallicMap),
        EmissiveTexture=this.Load(Value.EmissiveMap),
        Surface=new StageSurface {
            Blend=(StageSurfaceBlend)Math.Clamp((int)Value.Blend,0,3),TwoSided=Value.TwoSided,
            Opacity=Ratio(Value.Opacity,1f),MaskThreshold=Ratio(Value.MaskThreshold,0.5f),Refraction=Positive(Value.Refraction),
            HeightTexture=this.Load(Value.HeightMap),ParallaxDepth=Positive(Value.HeightDepth),
            ClearCoat=Ratio(Value.ClearCoat,0f),ClearCoatRoughness=Ratio(Value.ClearCoatRoughness,0.05f),
            SubsurfaceWrap=Ratio(Value.Scattering,0f),SubsurfaceColor=new Vector3(Ratio(Value.ScatterR,1f),Ratio(Value.ScatterG,0.35f),Ratio(Value.ScatterB,0.2f)),
            LayerAmount=Ratio(Value.LayerAmount,0f),LayerSlope=Ratio(Value.LayerSlope,0f),LayerSoftness=Ratio(Value.LayerSoftness,0.1f),LayerTexture=this.Load(Value.LayerMap),
            LayerColor=new Vector3(Ratio(Value.LayerR,0.9f),Ratio(Value.LayerG,0.92f),Ratio(Value.LayerB,0.95f)),LayerRoughness=Ratio(Value.LayerRoughness,0.8f),LayerMetallic=Ratio(Value.LayerMetallic,0f),
            UvScale=new Vector2(Finite(Value.TileU,1f),Finite(Value.TileV,1f)),UvOffset=new Vector2(Finite(Value.OffsetU,0f),Finite(Value.OffsetV,0f)),
            Toon=ToonOf(in Value),Outline=OutlineOf(in Value),
        },
    };
    private static float Finite(float Value,float Fallback){
        if(!float.IsFinite(Value)){ return Fallback; }
        return Value;
    }
    private static float Ratio(float Value,float Fallback)=>Math.Clamp(Finite(Value,Fallback),0f,1f);
    private static float Positive(float Value)=>Math.Max(Finite(Value,0f),0f);
}
/// <summary>
/// 割り当て済みの描画物へ、部品の表面を渡す。値が同じ間は何もしない。
/// 描画物は Entity が出てくるたびに作り直されるので、描画物ごとの材質の番号は毎フレーム確かめる。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TransformSync))]
[RunsBefore(typeof(Present))]
internal struct SurfaceMaterialSync:ISystem {
    public void Update(Entity Entity,in SurfaceMaterial Material,ref SurfaceMaterialRuntime Runtime,SurfaceTextures Textures,EngineHost Host){
        if(Host.Roster is not{ } Roster||Host.Renderer is not{ } Renderer||!Host.HasRenderObjects(Entity)){
            Runtime.Applied=false;
            return;
        }
        var Changed=!Runtime.Applied||!Runtime.Shown.Equals(Material)||Runtime.CaptureVersion!=Textures.CaptureVersion&&Textures.UsesCapture(in Material);
        if(Changed){
            Roster.SetSurface(Entity,Textures.ToStage(in Material),Renderer);
            Runtime.Applied=true;
            Runtime.Shown=Material;
            Runtime.CaptureVersion=Textures.CaptureVersion;
        }
        Roster.ApplySurface(Entity,Renderer,Host);
    }
}
