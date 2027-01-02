using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>直し方の案。<see cref="Apply"/> を呼ぶまで、ゲームのファイルは変わらない。</summary>
public sealed class DccAccessibilityFixes{
    private readonly Action Write;
    internal DccAccessibilityFixes(IReadOnlyList<string> Changes,IReadOnlyList<string> Files,DccAccessibilityReport After,Action Write){
        this.Changes=Changes;
        this.Files=Files;
        this.After=After;
        this.Write=Write;
    }
    /// <summary>何をどう変えるか。</summary>
    public IReadOnlyList<string> Changes{get;}
    /// <summary>書き換えるファイル。</summary>
    public IReadOnlyList<string> Files{get;}
    /// <summary>直した後に、もう一度調べた結果。</summary>
    public DccAccessibilityReport After{get;}
    public void Apply()=>this.Write();
}

public static partial class DccAccessibilityAuditor{
    /// <summary>
    /// 直せる物の直し方を探す。1 つずつ試して調べ直し、要改善が減った物だけを採る。この道具で作った画面は編集データを直し、ほかの画面は見た目ファイルを直す。
    /// </summary>
    public static DccAccessibilityFixes PlanFixes(string GameDirectory,string? EngineRoot=null){
        var Files=new DccUiHudFiles(GameDirectory,EngineRoot);
        var Drafts=new Dictionary<string,LookDraft>(StringComparer.Ordinal);
        var Changes=new List<string>();
        var Tried=new HashSet<(string,string,DccAccessibilityIssueKind)>();
        var Report=Audit(GameDirectory,Files);
        while(Report.Findings.FirstOrDefault(Finding=>Finding.Issue is {} Issue&&Tried.Add((Finding.File,Finding.Part,Issue.Kind))) is {} Next){
            if(!Drafts.TryGetValue(Next.File,out var Draft)){Drafts.Add(Next.File,Draft=new(GameDirectory,Files,Next.File));}
            foreach(var (Try,Text) in Draft.Ways(Next)){
                if(!Draft.Attempt(Try)){continue;}
                var After=Audit(GameDirectory,Files);
                if(After.Count(DccAccessibilityState.Failed)<Report.Count(DccAccessibilityState.Failed)&&After.Count(DccAccessibilityState.Unmeasured)<=Report.Count(DccAccessibilityState.Unmeasured)){
                    Draft.Keep();
                    Report=After;
                    Changes.Add(T($"「{Next.Part}」{Text}（{Next.File}）",$"“{Next.Part}”{Text} ({Next.File})",$"«{Next.Part}»{Text} ({Next.File})",$"“{Next.Part}”{Text}（{Next.File}）",$"‘{Next.Part}’{Text} ({Next.File})"));
                    break;
                }
                Draft.Undo();
            }
        }
        var Changed=Drafts.Values.Where(static Draft=>Draft.IsChanged).ToArray();
        return new(Changes,[..Changed.Select(static Draft=>Draft.Look)],Report,()=>{
            foreach(var Draft in Changed){Draft.Save(EngineRoot);}
        });
    }

    /// <summary>後ろの色に対して読める所まで、字の色を白か黒へ寄せる。変え方が一番小さい色を選ぶ。</summary>
    internal static Vector3? ReadableColor(Vector3 Color,IReadOnlyList<Vector3> Behind,float Needed){
        for(var Step=1;Step<=20;Step++){
            foreach(var End in new[]{Vector3.One,Vector3.Zero}){
                var Mixed=Vector3.Lerp(Color,End,Step/20f);
                if(Behind.All(Back=>ComputeContrastRatio(Mixed,Back)>=Needed*1.05f)){return Mixed;}
            }
        }
        return null;
    }
    private static string HexOf(Vector3 Color)=>$"#{(int)MathF.Round(Color.X*255f):X2}{(int)MathF.Round(Color.Y*255f):X2}{(int)MathF.Round(Color.Z*255f):X2}";

    /// <summary>見た目 1 つの、まだ保存していない直し。</summary>
    private sealed class LookDraft{
        private readonly string GameDirectory;
        private readonly DccUiHudFiles Files;
        private readonly UiLookEditor? Editor;
        /// <summary>縦 1080 の画面での大きさを、見た目ファイルの大きさに直す割合。</summary>
        private readonly float Share;
        private DccUiHudRecipe? Recipe;
        private DccUiHudRecipe? NextRecipe;
        private byte[] Kept;
        internal LookDraft(string GameDirectory,DccUiHudFiles Files,string Look){
            this.GameDirectory=GameDirectory;
            this.Files=Files;
            this.Look=Look;
            var Canvas=DccUiHudScene.CanvasOf(GameDirectory);
            this.Share=MathF.Min(Canvas.X,Canvas.Y)/1080f;
            this.Kept=Files.Read(Look)!;
            this.Recipe=DccAssetBridge.UiRecipeOf(GameDirectory,Look);
            if(this.Recipe==null){this.Editor=new(new(this.Kept,Path.Combine(GameDirectory,Look)),Served=>Files.Read(Served) is {} Bytes?Bytes:null);}
        }
        internal string Look{get;}
        internal bool IsChanged{get;private set;}

        /// <summary>試す直し方。編集データか、見た目ファイルの鍵。</summary>
        internal sealed record Way(Action<DccUiHudRecipe>? OnRecipe,string Json="",object[]? Path=null);

        internal IEnumerable<(Way Way,string Text)> Ways(DccAccessibilityFinding Finding){
            var Issue=Finding.Issue!;
            var (Value,Text,Paths)=Issue.Kind switch{
                DccAccessibilityIssueKind.Contrast=>(ReadableColor(Issue.Color,Issue.Behind!,Issue.Needed) is {} Color?JsonSerializer.Serialize(HexOf(Color)):"",T("の字の色を変える",": change the text color",": cambiar el color del texto","的文字颜色改变","의 글자색 바꾸기"),new[]{"color","label.color","value.color","help.color","shortcut.color","access.color"}),
                DccAccessibilityIssueKind.TextSize=>(this.Sized(SmallestText),T("の字を大きくする",": enlarge the text",": agrandar el texto","的文字放大","의 글자 키우기"),["size","label.size","value.size","help.size","shortcut.size","access.size"]),
                DccAccessibilityIssueKind.PressSize=>(this.Sized(DccUiHudEngine.SmallestPress),T("の押す場所を大きくする",": enlarge the press area",": agrandar la zona de pulsación","的点击区域放大","의 누르는 영역 키우기"),["height","width"]),
                _=>("",T("の残りが少ないときの色を変える",": change the low-remaining color",": cambiar el color de nivel bajo","的剩余量低时颜色改变","의 잔량이 적을 때 색 바꾸기"),["bar.fill"])
            };
            if(Issue.Kind==DccAccessibilityIssueKind.LowGauge){
                // 青、橙、黄、白、赤紫のうち、ふだんの色と一番見分けやすい色を使う。
                var Best=new[]{"#E5484D","#F28500","#F5E663","#FFFFFF","#2B9AF3","#CC79A7"}.MaxBy(Hex=>ColorGap(Issue.Color,HexToVec(Hex)))!;
                Value=JsonSerializer.Serialize(Best);
            }
            if(Value.Length==0){yield break;}
            if(this.Recipe!=null){
                yield return (new(Recipe=>Change(Recipe,Finding.Part,Issue.Kind,Value)),Text);
                yield break;
            }
            foreach(var Key in this.KeysOf(Finding.Part,Issue.Kind)){
                foreach(var Dotted in Paths){yield return (new(null,Value,["rules",Key,..Dotted.Split('.')]),Text);}
            }
        }
        private string Sized(float Length)=>MathF.Ceiling(Length*this.Share).ToString(CultureInfo.InvariantCulture);
        private static void Change(DccUiHudRecipe Recipe,string Part,DccAccessibilityIssueKind Kind,string Json){
            if(Kind==DccAccessibilityIssueKind.LowGauge){
                Recipe.LowHex=JsonSerializer.Deserialize<string>(Json)!;
                return;
            }
            if(Recipe.Elements.FirstOrDefault(Element=>Element.Name==Part) is not {} Found){return;}
            switch(Kind){
                case DccAccessibilityIssueKind.Contrast:Found.TextHex=JsonSerializer.Deserialize<string>(Json)!;break;
                case DccAccessibilityIssueKind.TextSize:Found.TextSize=float.Parse(Json,CultureInfo.InvariantCulture);break;
                default:
                    Found.Width=MathF.Max(Found.Width,float.Parse(Json,CultureInfo.InvariantCulture));
                    Found.Height=MathF.Max(Found.Height,float.Parse(Json,CultureInfo.InvariantCulture));
                    break;
            }
        }
        /// <summary>その部品だけに効く鍵。状態ごとの色があれば、そちらが強いので後で試す。</summary>
        private IEnumerable<string> KeysOf(string Part,DccAccessibilityIssueKind Kind){
            var Kinds=this.Files.Read(this.Look[..^"theme".Length]) is {} Own?KindsIn(Own,Part):[];
            if(Kinds.Count==0){Kinds=["item","text","toggle","slider","value","gauge"];}
            foreach(var Name in Kinds){
                var Key=Name+"#"+Part;
                if(Kind==DccAccessibilityIssueKind.LowGauge){
                    yield return Key+":low";
                    continue;
                }
                yield return Key;
                if(Kind==DccAccessibilityIssueKind.Contrast&&Name is "item" or "toggle" or "slider"){
                    yield return Key+":selected";
                    yield return Key+":on";
                }
            }
        }
        private static List<string> KindsIn(byte[] Screen,string Part){
            var Found=UiScreenDocument.Read(Screen,"",new UiProblems())?.Find(Part);
            if(Found==null){return [];}
            // 中に入れたメニューは、親の中では押す行として描かれる。
            if(Found.Kind==UiKind.Menu){return ["item"];}
            return [UiNames.Of(Found.Kind)];
        }

        internal bool Attempt(Way Way){
            if(Way.OnRecipe is {} Edit){
                this.NextRecipe=DccUiHudRecipe.ReadJson(this.Recipe!.ToJson());
                Edit(this.NextRecipe);
                var Served=new DccUiHudEngine.Paths(Path.GetDirectoryName(this.Look)!.Replace('\\','/'),Path.GetFileNameWithoutExtension(this.Look));
                var Made=DccUiHudEngine.Compile(this.NextRecipe,this.Files,Served);
                if(Made.Errors.Count>0){return false;}
                this.Files.Draft(Served.Screen,Encoding.UTF8.GetBytes(Made.Screen));
                this.Files.Draft(this.Look,Encoding.UTF8.GetBytes(Made.Look));
                return true;
            }
            try{
                if(this.Editor!.TrySet(Way.Json,Way.Path!).Count>0){return false;}
            }catch(ArgumentException){
                // その鍵に別の形の値が書いてある。この直し方は使えない。
                return false;
            }
            this.Files.Draft(this.Look,this.Editor.Document.Current);
            return true;
        }
        internal void Keep(){
            this.IsChanged=true;
            this.Kept=this.Files.Read(this.Look)!;
            if(this.NextRecipe!=null){this.Recipe=this.NextRecipe;}
        }
        internal void Undo(){
            this.Editor?.Document.Undo();
            this.Files.Draft(this.Look,this.Kept);
        }
        internal void Save(string? EngineRoot){
            if(this.Recipe!=null){
                DccAssetBridge.SaveUiHudAsset(this.GameDirectory,this.Recipe,DccUiHudEngine.SynthesizeUiSounds(this.Recipe),EngineRoot);
                return;
            }
            DccFileLog.BeforeWrite(Path.Combine(this.GameDirectory,this.Look));
            if(!this.Editor!.Document.Save()){throw new InvalidOperationException(T($"「{this.Look}」が、調べた後に別の所で変わりました。もう一度調べてください。",$"“{this.Look}” was changed elsewhere after the check. Check again.",$"«{this.Look}» se cambió en otro sitio después de la revisión. Vuelve a revisar.",$"“{this.Look}”在检查后被别处修改。请重新检查。",$"‘{this.Look}’이(가) 확인 뒤에 다른 곳에서 바뀌었습니다. 다시 확인하세요."));}
        }
    }
}
