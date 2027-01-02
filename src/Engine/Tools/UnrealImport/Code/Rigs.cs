using System.Globalization;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>手足を伸ばす骨組み（IKRigDefinition）の、目標と解き方の並び。</summary>
internal sealed class Rigs(Action<string> Miss){
    private readonly Dictionary<string,UnrealObject> All=new(StringComparer.Ordinal);
    internal void Add(string Package,string File_)=>this.All[Package]=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
    /// <summary>目標の名前と、付いている骨。</summary>
    internal List<(string Name,string Bone)> Goals(string Package){
        if(!this.All.TryGetValue(Package,out var Rig)){return [];}
        return [.. Rig.Children.Where(static Item=>Item.Name.StartsWith("IKRigEffectorGoal",StringComparison.Ordinal)).Select(static Item=>(Word(Item.Get("GoalName")),Word(Item.Get("BoneName")))).Where(static Item=>Item.Item1.Length>0).Distinct()];
    }
    /// <summary>解き方の並び。</summary>
    internal string Solvers(string Package){
        if(!this.All.TryGetValue(Package,out var Rig)){
            Miss(T("手足を伸ばす骨組みが無い：","No skeleton for limb IK: ","Falta el esqueleto para la IK de las extremidades: ","缺少用于肢体 IK 的骨架：","팔다리 IK에 쓸 뼈대가 없음: ")+Package);
            return "[]";
        }
        var Written=new List<string>();
        for(var Index=0;Rig.Get("SolverStack("+Index+")") is {Length:>0} Text;Index++){
            var Open=Text.IndexOf('(',StringComparison.Ordinal);
            if(Open<0){continue;}
            var Kind=Text[(Text.LastIndexOf('.',Open)+1)..Open];
            var Values=UnrealText.Struct(Text[Open..]);
            if(!UnrealText.Bool(Values.GetValueOrDefault("bIsEnabled"),true)){continue;}
            switch(Kind){
                case "IKRigBodyMoverSolver":Written.Add(Mover(Values));break;
                case "IKRigFullBodyIKSolver":Written.Add(Body(Values));break;
                default:Miss(T("手足を伸ばす解き方：","Limb IK solver: ","Solucionador de IK de extremidades: ","肢体 IK 解算器：","팔다리 IK 솔버: ")+Kind);break;
            }
        }
        return "["+string.Join(",",Written)+"]";
    }
    /// <summary>骨格の移し替えが、素材の場所から解き方を引く表。</summary>
    internal void WriteTable(System.Text.StringBuilder Text){
        Text.Append("internal static class 骨組みの表{\n    internal static 解き方[]? 解き方たち(string 場所)=>場所 switch{\n");
        foreach(var Package in this.All.Keys.Order(StringComparer.Ordinal)){Text.Append("        ").Append(Names.Quote(Package)).Append("=>").Append(this.Solvers(Package)).Append(",\n");}
        Text.Append("        _=>null,\n    };\n}\n");
    }
    private static string Mover(Dictionary<string,string> Values){
        var Settings=UnrealText.Struct(Values.GetValueOrDefault("Settings"));
        var Goals=Rows(Values,"AllGoalSettings").Select(static Item=>"("+Names.Quote(Word(Item.GetValueOrDefault("BoneName")))+","+Names.Quote(Word(Item.GetValueOrDefault("Goal")))+","+Real(Item,"InfluenceMultiplier",1)+")");
        string Three(string Before,string After)=>"new("+Real(Settings,Before+"X"+After,1)+","+Real(Settings,Before+"Y"+After,1)+","+Real(Settings,Before+"Z"+After,1)+")";
        return "new 胴を動かす("+Names.Quote(Word(Settings.GetValueOrDefault("StartBone")))+",["+string.Join(",",Goals)+"]){ 正="+Three("PositionPositive","")+",負="+Three("PositionNegative","")+",回す="+Three("Rotate","Alpha")
            +",場所の割合="+Real(Settings,"PositionAlpha",1)+",向きの割合="+Real(Settings,"RotationAlpha",1)+" }";
    }
    private static string Body(Dictionary<string,string> Values){
        var Settings=UnrealText.Struct(Values.GetValueOrDefault("Settings"));
        var Rows_=Rows(Values,"AllGoalSettings");
        var Goals=Rows_.Select(static Item=>"("+Names.Quote(Word(Item.GetValueOrDefault("BoneName")))+","+Names.Quote(Word(Item.GetValueOrDefault("Goal")))+")");
        var Powers=Rows_.Select(static Item=>"("+Real(Item,"PullChainAlpha",1)+","+Real(Item,"StrengthAlpha",1)+","+Real(Item,"PinRotation",1)+")");
        var Root=Settings.GetValueOrDefault("RootBehavior") switch{"PinToInput"=>"固定","Free"=>"自由",_=>"先に動かす"};
        var Stretch="false";
        if(UnrealText.Bool(Settings.GetValueOrDefault("bAllowStretch"),false)){Stretch="true";}
        return "new 体を引く("+Names.Quote(Word(Settings.GetValueOrDefault("RootBone")))+",["+string.Join(",",Goals)+"]){ 回数="+((int)UnrealText.Number(Settings.GetValueOrDefault("Iterations"),20)).ToString(CultureInfo.InvariantCulture)
            +",伸びる="+Stretch+",根元は=根元の扱い."+Root+",引く割合="+Real(Settings,"GlobalPullChainAlpha",1)+",最大の角="+Real(Settings,"MaxAngle",30)
            +",強さ=["+string.Join(",",Powers)+"],決まり=["+string.Join(",",Rows(Values,"AllBoneSettings").Select(Bone))+"] }";
    }
    private static string Bone(Dictionary<string,string> Item){
        string Limit(string Axis)=>"軸の決まり."+(Item.GetValueOrDefault(Axis) switch{"Locked"=>"固定","Limited"=>"範囲",_=>"自由"});
        string Three(string Before)=>"new("+Real(Item,Before+"X",0)+","+Real(Item,Before+"Y",0)+","+Real(Item,Before+"Z",0)+")";
        var Bend="";
        if(UnrealText.Bool(Item.GetValueOrDefault("bUsePreferredAngles"),false)){
            var Angles=UnrealText.Struct(Item.GetValueOrDefault("PreferredAngles"));
            Bend=",曲げたい=new("+Real(Angles,"X",0)+","+Real(Angles,"Y",0)+","+Real(Angles,"Z",0)+")";
        }
        return "new("+Names.Quote(Word(Item.GetValueOrDefault("Bone")))+"){ 回りにくさ="+Real(Item,"RotationStiffness",0)+",動きにくさ="+Real(Item,"PositionStiffness",0)
            +",X="+Limit("X")+",Y="+Limit("Y")+",Z="+Limit("Z")+",小さい側="+Three("Min")+",大きい側="+Three("Max")+Bend+" }";
    }
    private static List<Dictionary<string,string>> Rows(Dictionary<string,string> Values,string Name)=>[.. UnrealText.Struct(Values.GetValueOrDefault(Name)).Values.Select(static Item=>UnrealText.Struct(Item))];
    private static string Word(string? Text)=>UnrealText.Unquote(Text??"");
    private static string Real(Dictionary<string,string> Values,string Name,double Fallback)=>((float)UnrealText.Number(Values.GetValueOrDefault(Name),Fallback)).ToString("R",CultureInfo.InvariantCulture)+"f";
}
