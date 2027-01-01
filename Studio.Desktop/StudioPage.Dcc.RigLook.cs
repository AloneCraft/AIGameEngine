using System.Globalization;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>表情、衣装、髪と布を決める画面。歩かせたり走らせたりして、揺れを見る。</summary>
internal sealed partial class DccRigPane{
    private const string OwnModel="自分のモデル…";
    private static readonly (string Label,string Name)[] Faces=[("喜び","Joy"),("怒り","Anger"),("悲しみ","Sad"),("驚き","Surprise"),("目を閉じる","Blink"),("口を開く","MouthOpen")];
    private static readonly (string Label,string Name)[] Chains=[("髪","Hair"),("マント","Cape"),("腰の布","Skirt")];
    private static readonly (string Label,string Name)[] HeadgearNames=[("なし","None"),("額の飾り","Circlet"),("とんがり帽子","PointedHat"),("フード","Hood")];
    private static readonly (string Label,string Name)[] WeaponNames=[("なし","None"),("剣","LightBlade"),("杖","CrystalStaff"),("弓","Longbow")];
    private static readonly Dictionary<string,string> OutfitLabels=new(){["Knight"]="騎士",["Mage"]="魔法使い",["Ranger"]="レンジャー"};

    private DccCharacterLookRecipe Look=DccCharacterLookRecipe.CreateDefault();
    private DccRecipeBar LookBar=null!;
    private ComboBox LookModelBox=null!,OutfitBox=null!,HeadgearBox=null!,WeaponBox=null!,ClothesBox=null!,ChainBox=null!,MorphBox=null!,MorphFaceBox=null!;
    private CheckBox BlinkBox=null!,ChainOn=null!;
    private readonly Slider[] FaceSliders=new Slider[6];
    private readonly StackPanel MorphPanel=new(){Spacing=UiScale.Gap};
    private Slider StiffSlider=null!,DampSlider=null!,WeightSlider=null!,RoundSlider=null!,LengthSlider=null!;
    private Button PrimaryButton=null!,AccentButton=null!,HairButton=null!;
    private string[] LookModels=[""],ClothesNames=[""],MorphNames=[];
    private bool DressChanged;

    private void BuildLookPanel(){
        this.LookBar=new("見た目",this.GameDirectory,"Assets/Characters",".look.json","HeroLook",Json=>this.UseLook(DccCharacterLookRecipe.ReadJson(Json)),()=>this.UseLook(DccCharacterLookRecipe.CreateDefault()),this.Notify);
        this.LookModelBox=DccPaneParts.Choices("着せるキャラクター",[SampleName],Index=>this.ChangeLook(()=>{
            this.Look.Model=this.LookModels[Index];
            this.Look.ClothesMaterial="";
            this.ShowTab();
        }));
        this.OutfitBox=DccPaneParts.Choices("着せ替えプリセット",[""],Index=>this.ChangeLook(()=>{
            this.Look.ActiveOutfit=this.Look.Outfits[Index].PresetName;
            this.ShowOutfit();
        }));
        this.HeadgearBox=DccPaneParts.Choices("頭の飾り",[""],Index=>this.ChooseCarried(HeadgearNames,Index,(Outfit,Name,Model)=>(Outfit.Headgear,Outfit.HeadgearModel)=(Name,Model)));
        this.WeaponBox=DccPaneParts.Choices("武器",[""],Index=>this.ChooseCarried(WeaponNames,Index,(Outfit,Name,Model)=>(Outfit.Weapon,Outfit.WeaponModel)=(Name,Model)));
        this.ClothesBox=DccPaneParts.Choices("主な色を塗る材質",[""],Index=>this.ChangeLook(()=>this.Look.ClothesMaterial=this.ClothesNames[Index]));
        this.PrimaryButton=this.ColorChoice("主な色",()=>this.Look.Outfit.PrimaryHex,Value=>this.Look.Outfit.PrimaryHex=Value);
        this.AccentButton=this.ColorChoice("差し色",()=>this.Look.Outfit.AccentHex,Value=>this.Look.Outfit.AccentHex=Value);
        this.HairButton=this.ColorChoice("髪の色",()=>this.Look.HairHex,Value=>this.Look.HairHex=Value);
        this.LookPanel.Children.Add(Ui.Line("palette","表情"));
        this.LookPanel.Children.Add(this.LookBar);
        this.LookPanel.Children.Add(DccPaneParts.Note("着せるキャラクター"));
        this.LookPanel.Children.Add(this.LookModelBox);
        for(var Index=0;Index<Faces.Length;Index++){
            var Name=Faces[Index].Name;
            this.LookPanel.Children.Add(DccPaneParts.Slider(Faces[Index].Label,0,1,0,Value=>this.ChangeLook(()=>SetFace(this.Look.Expression,Name,(float)Value),Dress:false),out this.FaceSliders[Index]));
        }
        this.BlinkBox=DccPaneParts.Check("ときどき、まばたきする",true,On=>this.ChangeLook(()=>this.Look.AutoBlink=On,Dress:false));
        this.LookPanel.Children.Add(this.BlinkBox);
        this.MorphFaceBox=DccPaneParts.Choices("割り当てる表情",Faces.Select(static Entry=>Entry.Label),_=>this.ShowMorph());
        this.MorphBox=DccPaneParts.Choices("使う差分",[""],Index=>this.ChangeLook(()=>{
            var Face=Faces[this.MorphFaceBox.SelectedIndex].Name;
            if(Index==0){this.Look.MorphNames.Remove(Face);}
            else{this.Look.MorphNames[Face]=this.MorphNames[Index-1];}
            this.ShowFaces();
        },Dress:false));
        this.MorphPanel.Children.Add(DccPaneParts.Note("表情と、モデルの差分の組"));
        this.MorphPanel.Children.Add(Pair(this.MorphFaceBox,this.MorphBox));
        this.LookPanel.Children.Add(this.MorphPanel);
        this.ChainBox=DccPaneParts.Choices("揺れ物",Chains.Select(static Entry=>Entry.Label),_=>this.ShowChain());
        this.ChainOn=DccPaneParts.Check("付ける",true,On=>this.ChangeChain(Chain=>Chain.Enabled=On));
        foreach(var Item in new UIElement[]{
            Ui.Line("layers","衣装"),this.OutfitBox,
            DccPaneParts.Note("頭の飾りと武器"),Pair(this.HeadgearBox,this.WeaponBox),
            this.PrimaryButton,this.AccentButton,this.HairButton,
            DccPaneParts.Note("主な色を塗る材質"),this.ClothesBox,
            Ui.Line("motion","揺れ物"),this.ChainBox,this.ChainOn,
            this.ChainSlider("硬さ",0,60,static (Chain,Value)=>Chain.Stiffness=Value,out this.StiffSlider),
            this.ChainSlider("揺れの残り方",0,1,static (Chain,Value)=>Chain.Damping=Value,out this.DampSlider),
            this.ChainSlider("重さ",0,3,static (Chain,Value)=>Chain.GravityScale=Value,out this.WeightSlider),
            this.ChainSlider("体の太さ（布がよける）",0,0.5,static (Chain,Value)=>Chain.ColliderRadiusMeters=Value,out this.RoundSlider),
            this.ChainSlider("長さ（節の数）",2,8,static (Chain,Value)=>Chain.SegmentCount=(int)MathF.Round(Value),out this.LengthSlider),
            DccPaneParts.Note("動かして、揺れを確かめる"),
            MotionButtons(Kind=>this.Session.RequestState(Kind),"で揺れを見る")
        }){this.LookPanel.Children.Add(Item);}
        this.LengthSlider.StepFrequency=1;
        this.ShowLookValues();
    }

    private StackPanel ChainSlider(string Label,double Low,double High,Action<DccSpringBoneChain,float> Set,out Slider Slider)=>
        DccPaneParts.Slider(Label,Low,High,Low,Value=>this.ChangeChain(Chain=>Set(Chain,(float)Value)),out Slider);

    private Button ColorChoice(string Label,Func<string> Read,Action<string> Write){
        var Result=Ui.Button("palette",Label);
        Result.Click+=(_,_)=>{
            var Value=Convert.ToUInt32(Read().TrimStart('#'),16);
            var Picker=new ColorPicker{IsAlphaEnabled=false,IsMoreButtonVisible=false,RequestedTheme=ElementTheme.Dark,
                Color=Windows.UI.Color.FromArgb(255,(byte)(Value>>16),(byte)(Value>>8),(byte)Value)};
            Picker.ColorChanged+=(_,Args)=>{
                this.ChangeLook(()=>Write(string.Create(CultureInfo.InvariantCulture,$"#{Args.NewColor.R:X2}{Args.NewColor.G:X2}{Args.NewColor.B:X2}")));
                this.ShowColors();
            };
            Ui.Flyout(Picker).ShowAt(Result);
        };
        return Result;
    }

    private static void SetFace(DccExpressionWeights Face,string Name,float Value){
        switch(Name){
            case "Joy":Face.Joy=Value;break;
            case "Anger":Face.Anger=Value;break;
            case "Sad":Face.Sad=Value;break;
            case "Surprise":Face.Surprise=Value;break;
            case "Blink":Face.Blink=Value;break;
            default:Face.MouthOpen=Value;break;
        }
    }

    // ---- 画面に映す ----

    private void UseLook(DccCharacterLookRecipe Next){
        this.Look=Next;
        this.ShowLookValues();
        this.ShowTab();
    }

    private void ShowLookValues(){
        var Face=this.Look.Expression;
        float[] Values=[Face.Joy,Face.Anger,Face.Sad,Face.Surprise,Face.Blink,Face.MouthOpen];
        this.ShowValues(()=>{
            for(var Index=0;Index<Values.Length;Index++){this.FaceSliders[Index].Value=Values[Index];}
            this.BlinkBox.IsChecked=this.Look.AutoBlink;
        });
        this.Fill(this.OutfitBox,this.Look.Outfits.Select(static Entry=>OutfitLabels.GetValueOrDefault(Entry.PresetName,Entry.PresetName)),this.Look.Outfits.FindIndex(Entry=>Entry.PresetName==this.Look.ActiveOutfit));
        this.ShowOutfit();
        this.ShowChain();
    }

    private void ShowOutfit(){
        var Outfit=this.Look.Outfit;
        this.ShowCarried(this.HeadgearBox,HeadgearNames,Outfit.Headgear,Outfit.HeadgearModel);
        this.ShowCarried(this.WeaponBox,WeaponNames,Outfit.Weapon=="IronSword"?"LightBlade":Outfit.Weapon,Outfit.WeaponModel);
        this.ShowColors();
    }

    private void ShowCarried(ComboBox Box,(string Label,string Name)[] Names,string Chosen,string Model){
        string[] Labels=[..Names.Select(static Entry=>Entry.Label),OwnModel];
        var Selected=Array.FindIndex(Names,Entry=>Entry.Name==Chosen);
        if(Model.Length>0){
            Labels=[..Labels,Path.GetFileName(Model)];
            Selected=Labels.Length-1;
        }
        this.Fill(Box,Labels,Selected);
    }

    private void ShowColors(){
        Ui.SetLabel(this.PrimaryButton,"主な色 "+this.Look.Outfit.PrimaryHex);
        Ui.SetLabel(this.AccentButton,"差し色 "+this.Look.Outfit.AccentHex);
        Ui.SetLabel(this.HairButton,"髪の色 "+this.Look.HairHex);
    }

    private DccSpringBoneChain ChosenChain(){
        var Name=Chains[this.ChainBox.SelectedIndex].Name;
        var Found=this.Look.SpringChains.FirstOrDefault(Entry=>Entry.ChainName==Name);
        if(Found==null){
            Found=new(){ChainName=Name,Enabled=false};
            this.Look.SpringChains.Add(Found);
        }
        return Found;
    }

    private void ShowChain()=>this.ShowValues(()=>{
        if(this.LengthSlider==null){return;}
        var Chain=this.ChosenChain();
        this.ChainOn.IsChecked=Chain.Enabled;
        this.StiffSlider.Value=Chain.Stiffness;
        this.DampSlider.Value=Chain.Damping;
        this.WeightSlider.Value=Chain.GravityScale;
        this.RoundSlider.Value=Chain.ColliderRadiusMeters;
        this.RoundSlider.IsEnabled=Chain.ChainName!="Hair";
        this.LengthSlider.Value=Chain.SegmentCount;
    });

    private void ShowLook(){
        this.Session=new(DccLocomotionGraph.CreateDefault());
        this.LookModels=this.FillModels(this.LookModelBox,this.Look.Model,WithBones:true);
        this.UseModel(DccAssetBridge.ReadCharacter(this.GameDirectory(),this.Look.Model));
        if(!this.Figure!.CanMove){
            this.Report("このモデルの骨には、衣装を付けられません。「自動リグ」で骨を付けたモデルを選んでください。");
            return;
        }
        var Shape=this.Figure.Shape;
        if(this.Look.ClothesMaterial.Length==0&&this.Look.Model.Length==0){this.Look.ClothesMaterial="Clothes";}
        this.ClothesNames=["",..Shape.Materials];
        this.Fill(this.ClothesBox,this.ClothesNames.Select(static Name=>Name.Length==0?"塗らない":Name),Math.Max(0,Array.IndexOf(this.ClothesNames,this.Look.ClothesMaterial)));
        this.MorphNames=[..Shape.MorphNames];
        this.ShowMorph();
        this.ShowFaces();
        this.DressChanged=true;
        this.SummaryText.Text=this.MorphNames.Length==0?"このモデルには表情の差分がないため、表情は変えられません。":"つまみを動かすと、すぐに絵が変わります。";
    }

    private void ShowMorph(){
        if(this.MorphBox==null){return;}
        var Chosen=this.Look.MorphNames.GetValueOrDefault(Faces[this.MorphFaceBox.SelectedIndex].Name,"");
        this.Fill(this.MorphBox,["同じ名前の物",..this.MorphNames],Array.IndexOf(this.MorphNames,Chosen)+1);
    }

    /// <summary>モデルに差分が無い表情は、動かせなくする。</summary>
    private void ShowFaces(){
        for(var Index=0;Index<Faces.Length;Index++){this.FaceSliders[Index].IsEnabled=this.Look.MorphOf(Faces[Index].Name,this.MorphNames)!=null;}
        this.MorphPanel.Visibility=this.MorphNames.Length>0?Visibility.Visible:Visibility.Collapsed;
    }

    // ---- 変える ----

    private void ChangeLook(Action Work,bool Dress=true){
        if(this.Showing){return;}
        this.LookBar.MarkChanged();
        Work();
        this.DressChanged|=Dress;
    }

    private void ChangeChain(Action<DccSpringBoneChain> Work){
        if(!this.Showing){this.ChangeLook(()=>Work(this.ChosenChain()));}
    }

    private void ChooseCarried((string Label,string Name)[] Names,int Index,Action<DccOutfitPreset,string,string> Set){
        if(this.Showing||Index>Names.Length){return;}
        if(Index<Names.Length){
            this.ChangeLook(()=>Set(this.Look.Outfit,Names[Index].Name,""));
            return;
        }
        this.ShowOutfit();
        this.PickModel(Path=>{
            this.ChangeLook(()=>Set(this.Look.Outfit,"None",Path));
            this.ShowOutfit();
        });
    }

    /// <summary>衣装と揺れ物の作り直しは、1 コマに 1 回だけにする。</summary>
    private void ContinueLook(){
        if(!this.DressChanged||this.Figure is not {} Shown){return;}
        this.DressChanged=false;
        DccRecipeBar.Attempt(this.Report,()=>{
            var Folder=this.GameDirectory();
            Shown.Dress(this.Look,Path=>DccAssetBridge.ReadCharacter(Folder,Path));
        });
    }

    private void SaveLookNow(bool Place)=>this.LookBar.Save(Name=>{
        this.Look.Name=Name;
        this.Report(DccPaneParts.SavedText(this.SaveLook(this.Look,Place),Place));
    });
}
