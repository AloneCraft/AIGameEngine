using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>放出元の描き方（UE の Renderer）を、ゲームの側の <c>粒の描き方</c> の初期化の文にする。使う材質と形も集める。</summary>
internal sealed class Looks(Source Source){
    /// <summary>描くのに要る素材の場所。</summary>
    internal readonly SortedSet<string> Used=new(StringComparer.Ordinal);
    /// <summary>粒の計算が中身を読む素材。</summary>
    internal readonly Supplies Supplies=new(Source);
    private readonly Surfaces.MaterialFiles Files=new(Source);
    /// <summary>材質の図が、粒の年齢（0～1）を読むか。</summary>
    private bool ReadsAge(string? Path){
        var File=this.Files.Load(Path);
        for(var Step=0;Step<30&&File is{Class:"MaterialInstanceConstant"};Step++){File=this.Files.Load(UnrealText.Reference(File.Main.Get("Parent")));}
        return File?.All("MaterialExpressionParticleRelativeTime").Any()==true;
    }
    /// <summary>データの口が指す素材を集める。</summary>
    internal void Collect(JsonNode? Values){
        foreach(var Name in new[]{"defaultMesh","texture","field"}){
            if(Package(Text(Values?[Name])) is{Length:>0} Found){this.Supplies.Write(Found);}
        }
        foreach(var Name in new[]{"soundToPlay","channel"}){
            if(Package(Text(Values?[Name])) is{Length:>0} Found){this.Used.Add(Found);}
        }
    }
    /// <summary>粒の値の名前と、UE の結び付けの名前。</summary>
    private static readonly (string To,string From)[] Shared=[("位置","position"),("色","color"),("速さ","velocity"),("こまの番","subImageIndex"),("目へずらす","cameraOffset"),("見せる印","rendererVisibilityTag"),("乱数","materialRandom"),("材質の値0","dynamicMaterial")],
        Plate=[("大きさ","spriteSize"),("回り","spriteRotation"),("面の向き","spriteFacing"),("縦の向き","spriteAlignment"),("絵の倍","uVScale"),("中心","pivotOffset")],
        Shape=[("大きさ","scale"),("向き","meshOrientation"),("形の番","meshIndex")],
        Band=[("幅","ribbonWidth"),("ねじれ","ribbonTwist"),("面の向き","ribbonFacing"),("帯の番","ribbonId"),("つなぐ順","ribbonLinkOrder"),("若さ","normalizedAge")];
    /// <summary><c>描き方=[…]</c>。描く物が無ければ空。</summary>
    internal string Write(JsonNode Emitter,Func<string,string> Canonical,ICollection<string> Missing){
        var Made=new List<string>();
        foreach(var Item in Rows(Emitter["renderers"])){
            var Values=Item["values"]!;
            if(Values["bIsEnabled"]?.GetValue<bool>()==false){continue;}
            var Kind=Text(Item["class"]);
            Kind=Kind[(Kind.LastIndexOfAny(['.','/'])+1)..].TrimEnd('\'').Replace("Niagara","",StringComparison.Ordinal).Replace("RendererProperties","",StringComparison.Ordinal);
            var Parts=new List<string>();
            if(Text(Values["sourceMode"])=="Emitter"||Kind=="Volume"){Parts.Add("全体=true");}
            if(Values["rendererVisibility"]?.GetValue<int>() is{} Tag and not 0){Parts.Add($"見せる番={Tag}");}
            if(Name(Values["rendererEnabledBinding"]) is{Length:>0} Switch){Parts.Add($"有効=\"{Canonical(Switch)}\"");}
            if(Text(Values["sortMode"]) is "ViewDistance" or "ViewDepth"){Parts.Add("奥から=true");}
            void Bind((string To,string From)[] Names){
                foreach(var (To,From) in Names){
                    if(Values[From+"Binding"] is{} Row&&Row["bBindingExistsOnSource"]?.GetValue<bool>()==true){Parts.Add($"{To}=\"{Canonical(Name(Row))}\"");}
                }
            }
            // 材質へ渡す値の 2～4 組目（DynamicParameter の 1～3 番）。
            void More(){
                string[] Names=[.. Enumerable.Range(1,3).Select(Index=>{
                    if(Values[$"dynamicMaterial{Index}Binding"] is{} Row&&Row["bBindingExistsOnSource"]?.GetValue<bool>()==true){return Canonical(Name(Row));}
                    return "";
                })];
                // 年齢を読む材質には、使っていない 4 組目に入れて渡す（材質の側は SurfaceCompiler の ParticleRelativeTime）。
                if(Names[2].Length==0&&this.ReadsAge(Text(Values["material"]))){Names[2]="Particles.NormalizedAge";}
                if(Array.Exists(Names,static One=>One.Length>0)){Parts.Add($"材質の値の続き=[{string.Join(',',Names.Select(static One=>$"\"{One}\""))}]");}
            }
            void Sheet(){if(this.Asset(Values["material"]) is{} One){Parts.Add($"材質=\"{One}\"");}}
            void Frames(){
                var (Across,Down)=(Number(Values["subImageSize"]?["x"],1f),Number(Values["subImageSize"]?["y"],1f));
                if(Across!=1f||Down!=1f){Parts.Add($"こま=new({Real(Across)},{Real(Down)})");}
                if(Flag(Values,"bSubImageBlend")){Parts.Add("こまを混ぜる=true");}
            }
            Bind(Shared);
            More();
            switch(Kind){
                case "Sprite":
                    Sheet();
                    Frames();
                    Bind(Plate);
                    var Stand=Text(Values["alignment"]);
                    if(Stand!="Automatic"){Parts.Add("揃え=粒の揃え."+(Stand switch{"VelocityAligned"=>"速さ","CustomAlignment"=>"決めた向き",_=>"無し"}));}
                    var Face=Text(Values["facingMode"]);
                    if(Face!="Automatic"){Parts.Add("見る向き=粒の見る向き."+(Face switch{"FaceCameraPlane"=>"画面の面","CustomFacingVector"=>"決めた向き","FaceCameraPosition"=>"目の位置",_=>"画面"}));}
                    if(Face=="FaceCameraDistanceBlend"){Missing.Add(T("板の粒の向き ","Sprite particle facing mode ","Orientación de partículas sprite ","精灵粒子朝向 ","스프라이트 파티클 방향 ")+Face);}
                    var (Middle,High)=(Number(Values["pivotInUVSpace"]?["x"],0.5f),Number(Values["pivotInUVSpace"]?["y"],0.5f));
                    if(Middle!=0.5f||High!=0.5f){Parts.Add($"元の中心=new({Real(Middle)},{Real(High)})");}
                    if(Text(Values["cutoutMode"]) is not("None" or "")&&Text(Values["cutoutTexture"]) is not("None" or "")){Missing.Add(T("板の粒の切り抜き","Sprite particle cutout","Recorte de partículas sprite","精灵粒子裁剪","스프라이트 파티클 컷아웃"));}
                    Made.Add($"new 粒の板{{ {string.Join(',',Parts)}{this.Parameters(Values,Canonical)} }}");
                    break;
                case "Mesh":
                    Frames();
                    Bind(Shape);
                    if(Text(Values["facingMode"]) is var Look and not("Default" or "")){Parts.Add("見る向き=粒の見る向き."+(Look switch{"Velocity"=>"速さ","CameraPosition"=>"目の位置",_=>"画面の面"}));}
                    if(Flag(Values,"bLockedAxisEnable")){Missing.Add(T("形の粒の、軸を固定する指定","Mesh particle locked axis setting","Eje bloqueado en partículas de malla","网格粒子的锁定轴设置","메시 파티클의 축 고정 지정"));}
                    if(Flag(Values,"bEnableMeshFlipbook")){Missing.Add(T("形の粒の、形のこま送り","Mesh particle flipbook","Flipbook de partículas de malla","网格粒子的网格序列帧","메시 파티클의 메시 플립북"));}
                    Parts.Add($"形=[{string.Join(',',Rows(Values["meshes"]).Select(One=>this.Model(One,Values,Canonical)))}]");
                    Made.Add($"new 粒の形の群れ{{ {string.Join(',',Parts)}{this.Parameters(Values,Canonical)} }}");
                    break;
                case "Ribbon":
                    Sheet();
                    Bind(Band);
                    if(Values["ribbonUVDistance"] is{} Along&&Along["bBindingExistsOnSource"]?.GetValue<bool>()==true){Parts.Add($"長さ=\"{Canonical(Name(Along))}\"");}
                    if(Flag(Values,"bLinkOrderUseUniqueId")){Parts.Add("通し番号でつなぐ=true");}
                    if(Text(Values["facingMode"]) is "Custom" or "CustomSideVector"){Parts.Add("見る向き=粒の見る向き.決めた向き");}
                    if(Text(Values["shape"]) is not "Plane"){Missing.Add(T("帯の粒の断面 ","Ribbon particle cross section ","Sección de partículas de cinta ","条带粒子截面 ","리본 파티클 단면 ")+Text(Values["shape"]));}
                    Parts.Add($"貼り方0={Laid(Values["uV0Settings"],Missing)}");
                    Parts.Add($"貼り方1={Laid(Values["uV1Settings"],Missing)}");
                    Made.Add($"new 粒の帯{{ {string.Join(',',Parts)}{this.Parameters(Values,Canonical)} }}");
                    break;
                case "Volume":
                    Sheet();
                    foreach(var (To,From) in ((string,string)[])[("細かさ","volumeResolutionMaxAxis"),("大きさ","volumeWorldSpaceSize")]){
                        if(Name(Values[From+"Binding"]) is{Length:>0} Size){Parts.Add($"{To}=\"{Canonical(Size)}\"");}
                    }
                    if(Rows(Values["materialParameters"]?["attributeBindings"]).FirstOrDefault(static One=>Text(One["materialParameterName"])=="LocalPivot") is{} Middle_){Parts.Add($"中心=\"{Canonical(Name(Middle_["resolvedNiagaraVariable"]))}\"");}
                    Made.Add($"new 粒の体積{{ {string.Join(',',Parts)}{this.Parameters(Values,Canonical)} }}");
                    break;
                case "Component":
                    var Template=Values["templateComponent"];
                    Parts.Add($"部品=\"{Package(Text(Values["componentType"]))}\"");
                    if(this.Asset(Template?["asset"]) is{} System_){Parts.Add($"素材=\"{System_}\"");}
                    Parts.Add($"上限={Values["componentCountLimit"]?.GetValue<int>()??15}");
                    Parts.Add($"札で決める={(Flag(Values,"bAssignComponentsOnParticleId")?"true":"false")}");
                    Parts.Add($"結び=[{string.Join(',',Rows(Values["propertyBindings"]).Select(One=>$"(\"{Text(One["propertyName"])}\",\"{Canonical(Name(One["attributeBinding"]))}\")"))}]");
                    Made.Add($"new 粒の部品{{ {string.Join(',',Parts)} }}");
                    break;
                default:
                    Missing.Add(T("粒の描き方 ","Particle renderer ","Renderizador de partículas ","粒子渲染方式 ","파티클 렌더링 방식 ")+Kind);
                    break;
            }
        }
        if(Made.Count==0){return "";}
        return $"描き方=[{string.Join(',',Made)}]";
    }
    private string Model(JsonNode Item,JsonNode Values,Func<string,string> Canonical){
        var Parts=new List<string>{$"\"{this.Asset(Item["mesh"])}\""};
        var Outer=Name(Item["meshParameterBinding"]?["resolvedParameter"]);
        if(Outer.Length>0){Parts.Add($"結び:\"{Canonical(Outer)}\"");}
        string Three(string Field,float Default){
            var Row=Item[Field];
            float[] All=[Number(Row?["x"],Default),Number(Row?["y"],Default),Number(Row?["z"],Default)];
            if(Array.TrueForAll(All,One=>One==Default)){return "";}
            return $"new({string.Join(',',All.Select(Real))})";
        }
        if(Three("scale",1f) is{Length:>0} Scale){Parts.Add("倍:"+Scale);}
        if(Three("pivotOffset",0f) is{Length:>0} Shift){Parts.Add($"ずれ:{Shift},ずれは形の向き:{(Text(Item["pivotOffsetSpace"])=="Mesh"?"true":"false")}");}
        var Turn=((string[])["pitch","yaw","roll"]).Select(Axis=>Number(Item["rotation"]?[Axis],0f)).ToArray();
        if(Array.Exists(Turn,static One=>One!=0f)){Parts.Add($"回し:new({string.Join(',',Turn.Select(Real))})");}
        Parts.Add($"材質たち:[{string.Join(',',this.Surfaces(Text(Item["mesh"]),Values).Select(static One=>$"\"{One}\""))}]");
        return $"new({string.Join(',',Parts)})";
    }
    /// <summary>形の部分の順に並べた材質。UE の番号（スロット）ごとの差し替えも、ここで済ませる。</summary>
    private List<string> Surfaces(string Mesh,JsonNode Values){
        var Info=Source.File(Package(Mesh),".mesh.json");
        if(!File.Exists(Info)){return [];}
        var Facts=JsonNode.Parse(File.ReadAllText(Info))!;
        string[] Slots=[.. Rows(Facts["slots"]).Select(static One=>Package(Text(One["material"])))];
        if(Flag(Values,"bOverrideMaterials")){
            var Index=0;
            foreach(var Row in Rows(Values["overrideMaterials"])){
                var Own=Package(Text(Row["explicitMat"]));
                if(Own.Length>0&&Index<Slots.Length){Slots[Index]=Own;}
                Index++;
            }
        }
        var Result=new List<string>();
        foreach(var Slot in Rows(Facts["sections"]).Select(static One=>One.GetValue<int>()).Distinct().Order()){
            var Own="";
            if(Slot>=0&&Slot<Slots.Length){Own=Slots[Slot];}
            if(Own.Length>0){this.Used.Add(Own);}
            Result.Add(Own);
        }
        return Result;
    }
    /// <summary>放出元の値を、材質の値へ渡す結び付け。</summary>
    private string Parameters(JsonNode Values,Func<string,string> Canonical){
        var Made=Rows(Values["materialParameters"]?["attributeBindings"]).Select(One=>{
            var Child=Name(One["niagaraChildVariable"]);
            return $"new(\"{Text(One["materialParameterName"])}\",\"{Canonical(Name(One["resolvedNiagaraVariable"]))}\"{(Child.Length>0?$",\"{Child}\"":"")})";
        }).ToList();
        if(Made.Count==0){return "";}
        return $",材質へ=[{string.Join(',',Made)}]";
    }
    private static string Laid(JsonNode? Item,ICollection<string> Missing){
        var Way=Text(Item?["distributionMode"]);
        var Kind=Way switch{"ScaledUsingRibbonSegmentLength"=>"長さ","TiledOverRibbonLength"=>"繰り返し","TiledFromStartOverRibbonLength"=>"始めから繰り返し",_=>"均等"};
        if(Way is not("ScaledUniformly" or "ScaledUsingRibbonSegmentLength" or "TiledOverRibbonLength" or "TiledFromStartOverRibbonLength")){Missing.Add(T("帯の粒の貼り方 ","Ribbon particle UV mode ","Modo UV de partículas de cinta ","条带粒子 UV 模式 ","리본 파티클 UV 방식 ")+Way);}
        static string Free(JsonNode? Value){
            if(Text(Value)=="SmoothTransition"){return "true";}
            return "false";
        }
        string Two(string Field,float Default)=>$"new({Real(Number(Item?[Field]?["x"],Default))},{Real(Number(Item?[Field]?["y"],Default))})";
        return $"new(粒の貼り方.{Kind},{Free(Item?["leadingEdgeMode"])},{Free(Item?["trailingEdgeMode"])},{Real(Number(Item?["tilingLength"],100f))},{Two("scale",1f)},{Two("offset",0f)})";
    }
    private string? Asset(JsonNode? Item){
        var Found=Package(Text(Item));
        if(Found.Length==0){return null;}
        this.Used.Add(Found);
        return Found;
    }
    /// <summary>「種類'場所.名前'」から、素材の場所だけを取り出す。</summary>
    /// <summary>素材への参照から、素材の場所。エンジンの型（/Script/…）は、型の名前まで残す。</summary>
    internal static string Package(string Reference){
        if(Reference is "" or "None" or "null"){return "";}
        var From=Reference.IndexOf('\'');
        if(From>=0){Reference=Reference[(From+1)..].TrimEnd('\'');}
        var Dot=Reference.IndexOf('.',Reference.LastIndexOf('/')+1);
        if(Dot>=0&&!Reference.StartsWith("/Script/",StringComparison.Ordinal)){return Reference[..Dot];}
        return Reference;
    }
    /// <summary>結び付けか値の名前。「None」は空にする。</summary>
    private static string Name(JsonNode? Item){
        var Found=Text(Item?["paramMapVariable"]?["name"]??Item?["name"]);
        if(Found=="None"){return "";}
        return Found;
    }
    private static bool Flag(JsonNode? Item,string Name)=>Item?[Name]?.GetValueKind()==JsonValueKind.True;
    private static IEnumerable<JsonNode> Rows(JsonNode? Item){
        if(Item is JsonArray All){return All.OfType<JsonNode>();}
        return [];
    }
    private static string Text(JsonNode? Item){
        if(Item?.GetValueKind()==JsonValueKind.String){return Item.GetValue<string>();}
        return Item?.ToJsonString()??"";
    }
    private static float Number(JsonNode? Item,float Default){
        if(Item?.GetValueKind()==JsonValueKind.Number){return (float)Item.GetValue<double>();}
        return Default;
    }
    private static string Real(float Number)=>Number.ToString("R",CultureInfo.InvariantCulture)+"f";
}
