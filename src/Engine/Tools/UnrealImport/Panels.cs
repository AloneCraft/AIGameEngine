using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>世界の中に置いた画面（WidgetComponent）。画面を貼る板の形と、UE が画面の絵を貼るのに使う材質を書く。中の画面は、ゲームが作って描く。</summary>
internal sealed class Panels(Source Source,Materials Materials){
    private const string Folder="/Engine/EngineMaterials/Widget3DPassThrough_";
    private readonly HashSet<string> Written=new(StringComparer.Ordinal);
    internal void Write(Part Part,Pieces Result){
        if((Part.Value("Space")??"World")!="World"){
            Source.Miss(T("世界の中の画面：画面に重ねる置き方","World-space widgets: screen-space placement","Widgets en el mundo: colocación superpuesta a la pantalla","世界中的控件：叠加到屏幕的放置方式","월드 위젯: 화면에 겹치는 배치 방식"));
            return;
        }
        if((Part.Value("GeometryMode")??"Plane")!="Plane"){Source.Miss(T("世界の中の画面：曲げた板","World-space widgets: curved panel","Widgets en el mundo: panel curvado","世界中的控件：弯曲面板","월드 위젯: 휘어진 패널"));}
        var (Size,Pivot)=(UnrealText.Struct(Part.Value("DrawSize")),UnrealText.Struct(Part.Value("Pivot")));
        var (Width,Height)=((int)UnrealText.Number(Size.GetValueOrDefault("X"),500),(int)UnrealText.Number(Size.GetValueOrDefault("Y"),500));
        Result.Add("AIGameEngine.Runtime.Windows.StaticMesh",new(){["AssetPath"]=this.Board(Width,Height,UnrealText.Number(Pivot.GetValueOrDefault("X"),0.5),UnrealText.Number(Pivot.GetValueOrDefault("Y"),0.5))});
        Result.Add("AIGameEngine.Runtime.Windows.MeshMaterials",new(){["Paths"]=this.Material(Part)});
        Convert.Hide(Part,Result);
        Result.Add(Source.Root+".UE.UE世界の画面",new(){["クラス"]=UnrealText.Reference(Part.Value("WidgetClass"))??"",["幅"]=Width,["高さ"]=Height});
    }
    private string Material(Part Part){
        var Name=Part.Value("BlendMode") switch{"Opaque"=>"Opaque","Transparent"=>"Translucent",_=>"Masked"};
        if(!UnrealText.Bool(Part.Value("bIsTwoSided"),false)){Name+="_OneSided";}
        var Asset=Materials.Import(Folder+Name);
        var Values=new List<string>();
        void Color(string From,string To){
            if(Part.Value(From) is not{}Text){return;}
            var Row=UnrealText.Struct(Text);
            Values.Add(To+"="+string.Join(',',new[]{"R","G","B","A"}.Select(Side=>UnrealText.Number(Row.GetValueOrDefault(Side),1).ToString("R",CultureInfo.InvariantCulture))));
        }
        Color("TintColorAndOpacity","TintColorAndOpacity");
        Color("BackgroundColor","BackColor");
        if(Part.Value("OpacityFromTexture") is{}Clear){Values.Add("OpacityFromTexture="+Clear);}
        if(Asset.Length==0||Values.Count==0){return Asset;}
        return Asset+"?"+string.Join(';',Values);
    }
    /// <summary>1 点を 1cm にした板。UE は、部品から見て +X を向き、右が −Y、下が −Z になるように貼る。</summary>
    private string Board(int Width,int Height,double PivotX,double PivotY){
        var Name=string.Create(CultureInfo.InvariantCulture,$"{Width}x{Height}_{PivotX}_{PivotY}");
        var Asset="Assets/世界の画面/"+Name+".glb";
        if(!this.Written.Add(Asset)){return Asset;}
        var (Left,Top)=((float)(-Width*PivotX*0.01),(float)(Height*PivotY*0.01));
        var (Right,Bottom)=(Left+Width*0.01f,Top-Height*0.01f);
        var Colors=new byte[16];
        Colors.AsSpan().Fill(255);
        UnrealImport.Source.WriteBytes(Source.AssetFile(Asset),Glb.Write(Name,[new(0,Top,Left),new(0,Top,Right),new(0,Bottom,Left),new(0,Bottom,Right)],
            [.. Enumerable.Repeat(Vector3.UnitX,4)],[.. Enumerable.Repeat(new Vector4(0,0,1,1),4)],[new(0,0),new(1,0),new(0,1),new(1,1)],Colors,[0,1,2,1,3,2]));
        return Asset;
    }
}
