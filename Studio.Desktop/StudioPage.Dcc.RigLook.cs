using System.Globalization;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>表情、衣装、髪と布を決める画面。歩かせたり走らせたりして、揺れを見る。</summary>
internal sealed partial class DccRigPane{
    private static string OwnModel=>T("自分のモデル…","My model…","Mi modelo…","自己的模型…","내 모델…");
    private static (string Label,string Name)[] Faces=>[(T("喜び","Joy","Alegría","喜悦","기쁨"),"Joy"),(T("怒り","Anger","Enfado","愤怒","분노"),"Anger"),(T("悲しみ","Sad","Tristeza","悲伤","슬픔"),"Sad"),(T("驚き","Surprise","Sorpresa","惊讶","놀람"),"Surprise"),(T("目を閉じる","Eyes closed","Ojos cerrados","闭眼","눈 감기"),"Blink"),(T("口を開く","Mouth open","Boca abierta","张嘴","입 벌리기"),"MouthOpen")];
    private static (string Label,string Name)[] Chains=>[(T("髪","Hair","Pelo","头发","머리카락"),"Hair"),(T("マント","Cape","Capa","披风","망토"),"Cape"),(T("腰の布","Waist cloth","Faldón","腰布","허리 천"),"Skirt")];
    private static (string Label,string Name)[] HeadgearNames=>[(T("なし","None","Ninguno","无","없음"),"None"),(T("額の飾り","Forehead ornament","Adorno frontal","额饰","이마 장식"),"Circlet"),(T("とんがり帽子","Pointed hat","Sombrero puntiagudo","尖顶帽","뾰족 모자"),"PointedHat"),(T("フード","Hood","Capucha","兜帽","후드"),"Hood")];
    private static (string Label,string Name)[] WeaponNames=>[(T("なし","None","Ninguno","无","없음"),"None"),(T("剣","Sword","Espada","剑","검"),"LightBlade"),(T("杖","Staff","Bastón","法杖","지팡이"),"CrystalStaff"),(T("弓","Bow","Arco","弓","활"),"Longbow")];
    private static Dictionary<string,string> OutfitLabels=>new(){["Knight"]=T("騎士","Knight","Caballero","骑士","기사"),["Mage"]=T("魔法使い","Mage","Mago","法师","마법사"),["Ranger"]=T("レンジャー","Ranger","Explorador","游侠","레인저")};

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
        this.LookBar=new(T("見た目","Look","Aspecto","外观","외형"),this.GameDirectory,"Assets/Characters",".look.json","HeroLook",Json=>this.UseLook(DccCharacterLookRecipe.ReadJson(Json)),()=>this.UseLook(DccCharacterLookRecipe.CreateDefault()),this.Notify);
        this.LookModelBox=DccPaneParts.Choices(T("着せるキャラクター","Character to dress","Personaje a vestir","换装角色","옷 입힐 캐릭터"),[SampleName],Index=>this.ChangeLook(()=>{
            this.Look.Model=this.LookModels[Index];
            this.Look.ClothesMaterial="";
            this.ShowTab();
        }));
        this.OutfitBox=DccPaneParts.Choices(T("着せ替えプリセット","Outfit preset","Conjunto predefinido","换装预设","의상 프리셋"),[""],Index=>this.ChangeLook(()=>{
            this.Look.ActiveOutfit=this.Look.Outfits[Index].PresetName;
            this.ShowOutfit();
        }));
        this.HeadgearBox=DccPaneParts.Choices(T("頭の飾り","Headgear","Tocado","头饰","머리 장식"),[""],Index=>this.ChooseCarried(HeadgearNames,Index,(Outfit,Name,Model)=>(Outfit.Headgear,Outfit.HeadgearModel)=(Name,Model)));
        this.WeaponBox=DccPaneParts.Choices(T("武器","Weapon","Arma","武器","무기"),[""],Index=>this.ChooseCarried(WeaponNames,Index,(Outfit,Name,Model)=>(Outfit.Weapon,Outfit.WeaponModel)=(Name,Model)));
        this.ClothesBox=DccPaneParts.Choices(T("主な色を塗る材質","Material for main color","Material del color principal","主色材质","주 색을 칠할 재질"),[""],Index=>this.ChangeLook(()=>this.Look.ClothesMaterial=this.ClothesNames[Index]));
        this.PrimaryButton=this.ColorChoice(T("主な色","Main color","Color principal","主色","주 색"),()=>this.Look.Outfit.PrimaryHex,Value=>this.Look.Outfit.PrimaryHex=Value);
        this.AccentButton=this.ColorChoice(T("差し色","Accent color","Color de acento","点缀色","보조 색"),()=>this.Look.Outfit.AccentHex,Value=>this.Look.Outfit.AccentHex=Value);
        this.HairButton=this.ColorChoice(T("髪の色","Hair color","Color del pelo","发色","머리색"),()=>this.Look.HairHex,Value=>this.Look.HairHex=Value);
        this.LookPanel.Children.Add(Ui.Line("palette",T("表情","Expression","Expresión","表情","표정")));
        this.LookPanel.Children.Add(this.LookBar);
        this.LookPanel.Children.Add(DccPaneParts.Note(T("着せるキャラクター","Character to dress","Personaje a vestir","换装角色","옷 입힐 캐릭터")));
        this.LookPanel.Children.Add(this.LookModelBox);
        for(var Index=0;Index<Faces.Length;Index++){
            var Name=Faces[Index].Name;
            this.LookPanel.Children.Add(DccPaneParts.Slider(Faces[Index].Label,0,1,0,Value=>this.ChangeLook(()=>SetFace(this.Look.Expression,Name,(float)Value),Dress:false),out this.FaceSliders[Index]));
        }
        this.BlinkBox=DccPaneParts.Check(T("ときどき、まばたきする","Blink now and then","Parpadear de vez en cuando","偶尔眨眼","가끔 눈 깜빡이기"),true,On=>this.ChangeLook(()=>this.Look.AutoBlink=On,Dress:false));
        this.LookPanel.Children.Add(this.BlinkBox);
        this.MorphFaceBox=DccPaneParts.Choices(T("割り当てる表情","Expression to assign","Expresión a asignar","要分配的表情","할당할 표정"),Faces.Select(static Entry=>Entry.Label),_=>this.ShowMorph());
        this.MorphBox=DccPaneParts.Choices(T("使う差分","Morph to use","Morfo a usar","使用的变形","사용할 모프"),[""],Index=>this.ChangeLook(()=>{
            var Face=Faces[this.MorphFaceBox.SelectedIndex].Name;
            if(Index==0){this.Look.MorphNames.Remove(Face);}
            else{this.Look.MorphNames[Face]=this.MorphNames[Index-1];}
            this.ShowFaces();
        },Dress:false));
        this.MorphPanel.Children.Add(DccPaneParts.Note(T("表情と、モデルの差分の組","Expression and model morph pairs","Pares expresión–morfo","表情与模型变形的组合","표정과 모델 모프의 짝")));
        this.MorphPanel.Children.Add(Pair(this.MorphFaceBox,this.MorphBox));
        this.LookPanel.Children.Add(this.MorphPanel);
        this.ChainBox=DccPaneParts.Choices(T("揺れ物","Swaying item","Elemento oscilante","摆动物","흔들림 대상"),Chains.Select(static Entry=>Entry.Label),_=>this.ShowChain());
        this.ChainOn=DccPaneParts.Check(T("付ける","Attach","Activar","启用","적용"),true,On=>this.ChangeChain(Chain=>Chain.Enabled=On));
        foreach(var Item in new UIElement[]{
            Ui.Line("layers",T("衣装","Outfit","Vestuario","服装","의상")),this.OutfitBox,
            DccPaneParts.Note(T("頭の飾りと武器","Headgear and weapon","Tocado y arma","头饰和武器","머리 장식과 무기")),Pair(this.HeadgearBox,this.WeaponBox),
            this.PrimaryButton,this.AccentButton,this.HairButton,
            DccPaneParts.Note(T("主な色を塗る材質","Material for main color","Material del color principal","主色材质","주 색을 칠할 재질")),this.ClothesBox,
            Ui.Line("motion",T("揺れ物","Swaying items","Elementos oscilantes","摆动物","흔들림 대상")),this.ChainBox,this.ChainOn,
            this.ChainSlider(T("硬さ","Stiffness","Rigidez","硬度","뻣뻣함"),0,60,static (Chain,Value)=>Chain.Stiffness=Value,out this.StiffSlider),
            this.ChainSlider(T("揺れの残り方","Damping","Persistencia del balanceo","摆动保持度","흔들림 지속"),0,1,static (Chain,Value)=>Chain.Damping=Value,out this.DampSlider),
            this.ChainSlider(T("重さ","Weight","Peso","重量","무게"),0,3,static (Chain,Value)=>Chain.GravityScale=Value,out this.WeightSlider),
            this.ChainSlider(T("体の太さ（布がよける）","Body width (cloth avoids it)","Grosor del cuerpo (la tela lo esquiva)","身体粗细（布料避开）","몸 굵기(천이 피함)"),0,0.5,static (Chain,Value)=>Chain.ColliderRadiusMeters=Value,out this.RoundSlider),
            this.ChainSlider(T("長さ（節の数）","Length (joints)","Longitud (segmentos)","长度（节数）","길이(마디 수)"),2,8,static (Chain,Value)=>Chain.SegmentCount=(int)MathF.Round(Value),out this.LengthSlider),
            DccPaneParts.Note(T("動かして、揺れを確かめる","Move to check the sway","Mueve para ver la oscilación","动起来查看摆动","움직여서 흔들림 확인")),
            MotionButtons(Kind=>this.Session.RequestState(Kind),T("で揺れを見る"," (see sway)"," (ver oscilación)","并查看摆动"," 흔들림 보기"))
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
        Ui.SetLabel(this.PrimaryButton,T("主な色 ","Main color ","Color principal ","主色 ","주 색 ")+this.Look.Outfit.PrimaryHex);
        Ui.SetLabel(this.AccentButton,T("差し色 ","Accent color ","Color de acento ","点缀色 ","보조 색 ")+this.Look.Outfit.AccentHex);
        Ui.SetLabel(this.HairButton,T("髪の色 ","Hair color ","Color del pelo ","发色 ","머리색 ")+this.Look.HairHex);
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
            this.Report(T("このモデルの骨には、衣装を付けられません。「自動リグ」で骨を付けたモデルを選んでください。","This model's bones cannot wear outfits. Pick a model rigged with “Auto rig”.","El esqueleto de este modelo no admite vestuario. Elige un modelo con huesos de “Auto rig”.","此模型的骨骼无法穿戴服装。请选择用“自动绑定”添加了骨骼的模型。","이 모델의 뼈에는 의상을 붙일 수 없습니다. ‘자동 리그’로 뼈를 붙인 모델을 고르세요."));
            return;
        }
        var Shape=this.Figure.Shape;
        if(this.Look.ClothesMaterial.Length==0&&this.Look.Model.Length==0){this.Look.ClothesMaterial="Clothes";}
        this.ClothesNames=["",..Shape.Materials];
        this.Fill(this.ClothesBox,this.ClothesNames.Select(static Name=>Name.Length==0?T("塗らない","Don't paint","No pintar","不上色","칠하지 않음"):Name),Math.Max(0,Array.IndexOf(this.ClothesNames,this.Look.ClothesMaterial)));
        this.MorphNames=[..Shape.MorphNames];
        this.ShowMorph();
        this.ShowFaces();
        this.DressChanged=true;
        this.SummaryText.Text=this.MorphNames.Length==0?T("このモデルには表情の差分がないため、表情は変えられません。","This model has no expression morphs, so expressions cannot change.","Este modelo no tiene morfos de expresión, así que no se puede cambiar.","此模型没有表情变形，无法更改表情。","이 모델에는 표정 모프가 없어 표정을 바꿀 수 없습니다."):T("つまみを動かすと、すぐに絵が変わります。","Move a slider to update the picture right away.","Mueve un control y la imagen cambia al momento.","拖动滑块，画面立即变化。","슬라이더를 움직이면 그림이 바로 바뀝니다.");
    }

    private void ShowMorph(){
        if(this.MorphBox==null){return;}
        var Chosen=this.Look.MorphNames.GetValueOrDefault(Faces[this.MorphFaceBox.SelectedIndex].Name,"");
        this.Fill(this.MorphBox,[T("同じ名前の物","Same name","Mismo nombre","同名项","같은 이름"),..this.MorphNames],Array.IndexOf(this.MorphNames,Chosen)+1);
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
