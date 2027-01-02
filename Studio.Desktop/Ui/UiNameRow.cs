using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>名前だけの一覧の 1 行。種類に合うアイコンを付け、ファイルは名前を先に、フォルダーを後ろに薄く出す。</summary>
public sealed partial class UiNameRow:UserControl{
    public static readonly DependencyProperty ValueProperty=DependencyProperty.Register(
        nameof(Value),typeof(object),typeof(UiNameRow),new PropertyMetadata("",(Target,_)=>((UiNameRow)Target).Draw()));
    private string Kind="file";

    public UiNameRow()=>this.IsTabStop=false;

    public object Value{
        get=>this.GetValue(ValueProperty);
        set=>this.SetValue(ValueProperty,value);
    }
    /// <summary>一覧の種類。<c>file</c>、<c>game</c>、<c>template</c>、<c>component</c>、<c>group</c> のどれか。</summary>
    public string Set{
        get=>this.Kind;
        set{this.Kind=value;this.Draw();}
    }

    private void Draw(){
        var Text=this.Value?.ToString()??"";
        var Shown=this.Value is UiTitle Title?Title.Label:Text;
        if(this.Kind!="file"){
            this.Content=Ui.Line(this.Kind switch{
                "template"=>TemplateIcon(Text),
                "component"=>ComponentIcon(Text),
                "group"=>"struct",
                _=>"game",
            },Shown);
            return;
        }
        var Folder=Path.GetDirectoryName(Text)?.Replace('\\','/');
        this.Content=Ui.Line(FileIcon(Text),Path.GetFileName(Text),Folder);
        ToolTipService.SetToolTip(this,Text);
    }

    private static string TemplateIcon(string Name)=>Name switch{
        "FirstPerson"=>"eye",
        "ThirdPerson"=>"person",
        "TopDown"=>"top",
        "Vehicle"=>"car",
        _=>"game",
    };

    /// <summary>部品の型名（名前空間は付けても付けなくてもよい）に合うアイコン。</summary>
    internal static string ComponentIcon(string Type)=>Type[(Type.LastIndexOf('.')+1)..] switch{
        "Transform"=>"move",
        "Sequence"=>"timeline",
        "SequenceRole"=>"person",
        "PlayerStart"=>"flag",
        "Terrain"=>"ramp",
        "ParticleBurst"=>"motion",
        "MoveIntent" or "ClickDestination"=>"goto",
        "PlayerActions"=>"keyboard",
        "RigidBody" or "Collider" or "StaticMeshCollider"=>"contact",
        var Name when Name.EndsWith("Light",StringComparison.Ordinal)=>"light",
        var Name when Name.Contains("Sky")||Name.Contains("Cloud")||Name.Contains("Fog")=>"sky",
        var Name when Name.Contains("Camera")||Name.Contains("View")=>"eye",
        var Name when Name.Contains("Character")||Name.Contains("Skeletal")||Name.Contains("Locomotion")||Name.Contains("Pose")=>"person",
        var Name when Name.Contains("Mesh")=>"mesh",
        var Name when Name.Contains("Audio")=>"sound",
        var Name when Name.Contains("Physics")=>"contact",
        var Name when Name.Contains("Text")=>"text",
        var Name when Name.Contains("PostProcess")||Name.Contains("Shadow")||Name.Contains("Illumination")=>"sliders",
        _=>"struct",
    };

    /// <summary>シーンの物のアイコン。見た目や役割を表す部品を先に選ぶ。</summary>
    internal static string NodeIcon(IReadOnlyList<string> Types,bool HasChildren){
        foreach(var Icon in new[]{"timeline","light","sky","flag","person","eye","sound","motion","ramp","mesh"}){
            if(Types.Any(Type=>ComponentIcon(Type)==Icon)){return Icon;}
        }
        if(HasChildren){return "folder";}
        return "cube";
    }

    /// <summary>シーンの物の種類を表す短い名前。アイコンと同じ部品から決める。</summary>
    internal static string NodeType(IReadOnlyList<string> Types,bool HasChildren){
        var Icon=NodeIcon(Types,HasChildren);
        if(Icon=="folder"){return T("フォルダー","Folder","Carpeta","文件夹","폴더");}
        var Found=Types.FirstOrDefault(Type=>ComponentIcon(Type)==Icon);
        return Found==null?T("アクター","Actor","Actor","Actor","액터"):AIGameEngine.Authoring.ComponentCatalog.LabelOf(Found);
    }

    internal static string FileIcon(string PathName)=>Path.GetExtension(PathName).ToLowerInvariant() switch{
        ".cs"=>"cs",
        ".json" when PathName.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)=>"cube",
        ".json"=>"json",
        _=>"file",
    };
}
/// <summary>見出しの名前。<see cref="Name"/> は API の名前で、絵はこれで選ぶ。画面には <see cref="Label"/> を出す。</summary>
internal sealed record UiTitle(string Name,string Label){
    public override string ToString()=>this.Name;
}
