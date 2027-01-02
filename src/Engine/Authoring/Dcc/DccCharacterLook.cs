using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public sealed class DccExpressionWeights{
    public float Joy{get;set;}
    public float Anger{get;set;}
    public float Sad{get;set;}
    public float Surprise{get;set;}
    public float Blink{get;set;}
    public float MouthOpen{get;set;}
}

public sealed class DccSpringBoneChain{
    public required string ChainName{get;set;}
    public float Stiffness{get;set;}=18f;
    public float Damping{get;set;}=0.86f;
    public float GravityScale{get;set;}=1.0f;
    public float ColliderRadiusMeters{get;set;}=0.18f;
    public int SegmentCount{get;set;}=4;
    /// <summary>付けるか。</summary>
    public bool Enabled{get;set;}=true;
}

public sealed class DccOutfitPreset{
    public required string PresetName{get;set;}
    public string Headgear{get;set;}="None";
    public string TopArmor{get;set;}="Tunic";
    public string Cloak{get;set;}="TravelCape";
    public string Weapon{get;set;}="IronSword";
    public string PrimaryHex{get;set;}="#5A6CE0";
    public string AccentHex{get;set;}="#E8C268";
    /// <summary>頭の飾りと武器に使うモデル（<c>Assets/…/名前.glb</c>）。空なら、上の名前の形を道具が作る。</summary>
    public string HeadgearModel{get;set;}="";
    public string WeaponModel{get;set;}="";
}

/// <summary>
/// #2 キャラクター表情ブレンドシェイプ・衣装着せ替え・髪/マント/スカート揺れ物物理の非破壊レシピ。
/// </summary>
public sealed class DccCharacterLookRecipe{
    public required string Name{get;set;}
    public DccExpressionWeights Expression{get;set;}=new();
    public List<DccSpringBoneChain> SpringChains{get;set;}=[];
    public string ActiveOutfit{get;set;}="Knight";
    public List<DccOutfitPreset> Outfits{get;set;}=[];
    /// <summary>着せるキャラクター（「自動リグ」で骨を付けた <c>Assets/…/名前.glb</c>）。空なら、見本の体。</summary>
    public string Model{get;set;}="";
    public string HairHex{get;set;}="#5A3A22";
    /// <summary>衣装の色を塗る、体の材質の名前。空なら塗らない。</summary>
    public string ClothesMaterial{get;set;}="";
    /// <summary>ときどき、まばたきする。</summary>
    public bool AutoBlink{get;set;}=true;
    /// <summary>差分の名前が決まりと違うモデルのための、表情と差分の名前の組。</summary>
    public Dictionary<string,string> MorphNames{get;set;}=[];

    [System.Text.Json.Serialization.JsonIgnore]public DccOutfitPreset Outfit=>this.Outfits.FirstOrDefault(Entry=>Entry.PresetName==this.ActiveOutfit)
        ??throw new InvalidDataException(T($"衣装「{this.ActiveOutfit}」は、この設定にありません。",$"The outfit “{this.ActiveOutfit}” is not in these settings.",$"El atuendo “{this.ActiveOutfit}” no está en esta configuración.",$"此设置中没有服装“{this.ActiveOutfit}”。",$"의상 '{this.ActiveOutfit}'은(는) 이 설정에 없습니다."));

    /// <summary>付ける揺れ物。付けないときは null。</summary>
    public DccSpringBoneChain? Chain(string Name)=>this.SpringChains.FirstOrDefault(Entry=>Entry.ChainName==Name&&Entry.Enabled);

    /// <summary>表情 1 つに使う、モデルの差分の名前。無ければ null。</summary>
    public string? MorphOf(string Expression,IReadOnlyList<string> Names){
        if(this.MorphNames.TryGetValue(Expression,out var Chosen)&&Chosen.Length>0){return Names.Contains(Chosen)?Chosen:null;}
        return Names.FirstOrDefault(Name=>Name.Equals(Expression,StringComparison.OrdinalIgnoreCase));
    }

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccCharacterLookRecipe);

    public static DccCharacterLookRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccCharacterLookRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException(T("見た目の設定に名前がありません。","The look settings have no name.","La configuración de apariencia no tiene nombre.","外观设置没有名称。","모양 설정에 이름이 없습니다."));
        }
        Recipe.Check();
        return Recipe;
    }

    private void Check(){
        this.Model??="";
        this.ClothesMaterial??="";
        this.MorphNames??=[];
        this.Expression??=new();
        this.SpringChains??=[];
        this.Outfits??=[];
        DccOutfitShapes.ReadColor(this.HairHex);
        foreach(var Entry in this.Outfits){
            Entry.HeadgearModel??="";
            Entry.WeaponModel??="";
            if(!DccOutfitShapes.Headgears.Contains(Entry.Headgear)){throw new InvalidDataException(T($"頭の飾り「{Entry.Headgear}」は使えません。",$"The headgear “{Entry.Headgear}” cannot be used.",$"No se puede usar el adorno de cabeza “{Entry.Headgear}”.",$"头饰“{Entry.Headgear}”无法使用。",$"머리 장식 '{Entry.Headgear}'은(는) 사용할 수 없습니다."));}
            if(Entry.Weapon!="IronSword"&&!DccOutfitShapes.Weapons.Contains(Entry.Weapon)){throw new InvalidDataException(T($"武器「{Entry.Weapon}」は使えません。",$"The weapon “{Entry.Weapon}” cannot be used.",$"No se puede usar el arma “{Entry.Weapon}”.",$"武器“{Entry.Weapon}”无法使用。",$"무기 '{Entry.Weapon}'은(는) 사용할 수 없습니다."));}
            DccOutfitShapes.ReadColor(Entry.PrimaryHex);
            DccOutfitShapes.ReadColor(Entry.AccentHex);
        }
        _=this.Outfit;
        foreach(var Entry in this.SpringChains){
            if(Entry.ChainName is not ("Hair" or "Cape" or "Skirt")||Entry.SegmentCount is <2 or >8||!(Entry.Stiffness is >=0f and <=100f)||!(Entry.Damping is >=0f and <=1f)||!(Entry.GravityScale is >=0f and <=5f)||!(Entry.ColliderRadiusMeters is >=0f and <=1f)){
                throw new InvalidDataException(T($"揺れ物「{Entry.ChainName}」の値が、使える範囲の外です。",$"The values of the swaying part “{Entry.ChainName}” are out of range.",$"Los valores del elemento oscilante “{Entry.ChainName}” están fuera de rango.",$"摆动物“{Entry.ChainName}”的值超出可用范围。",$"흔들림 요소 '{Entry.ChainName}'의 값이 사용할 수 있는 범위를 벗어났습니다."));
            }
        }
    }

    public static DccCharacterLookRecipe CreateDefault(string Name="HeroLook")=>new(){
        Name=Name,
        Expression=new DccExpressionWeights{Joy=0.25f,MouthOpen=0.10f},
        ActiveOutfit="Knight",
        SpringChains=[
            new DccSpringBoneChain{ChainName="Hair",Stiffness=22f,Damping=0.84f,GravityScale=0.85f,ColliderRadiusMeters=0.16f,SegmentCount=4},
            new DccSpringBoneChain{ChainName="Cape",Stiffness=12f,Damping=0.88f,GravityScale=1.15f,ColliderRadiusMeters=0.22f,SegmentCount=5},
            new DccSpringBoneChain{ChainName="Skirt",Stiffness=16f,Damping=0.85f,GravityScale=1.0f,ColliderRadiusMeters=0.20f,SegmentCount=4}
        ],
        Outfits=[
            new DccOutfitPreset{PresetName="Knight",Headgear="Circlet",TopArmor="SilverPlate",Cloak="RoyalCape",Weapon="LightBlade",PrimaryHex="#5A72E0",AccentHex="#F0C866"},
            new DccOutfitPreset{PresetName="Mage",Headgear="PointedHat",TopArmor="ArcaneRobe",Cloak="StarMantle",Weapon="CrystalStaff",PrimaryHex="#7A4CE0",AccentHex="#5CE0D8"},
            new DccOutfitPreset{PresetName="Ranger",Headgear="Hood",TopArmor="LeatherVest",Cloak="ForestCloak",Weapon="Longbow",PrimaryHex="#3E8C58",AccentHex="#D6A85C"}
        ]
    };
}

public sealed record DccSpringChainFrame(int Tick,string ChainName,IReadOnlyList<Vector3> Points);

public static class DccCharacterLookSimulator{
    public const int TickRate=60;

    /// <summary>会話カットシーンの感情と口開きをキャラクター表情ブレンドシェイプへ直接マッピングする。</summary>
    public static DccExpressionWeights MapDialogueEmotionToExpression(DccDialogueEmotion Emotion,float MouthOpen){
        var ClampedMouth=Math.Clamp(MouthOpen,0f,1f);
        return new DccExpressionWeights{
            Joy=Emotion==DccDialogueEmotion.Joy?0.90f:0f,
            Anger=Emotion==DccDialogueEmotion.Anger?0.90f:0f,
            Sad=Emotion==DccDialogueEmotion.Sad?0.85f:0f,
            Surprise=Emotion==DccDialogueEmotion.Surprise?0.95f:0f,
            Blink=0f,
            MouthOpen=ClampedMouth
        };
    }

    /// <summary>髪・マント・スカートの 60Hz 決定論バネ物理（胴体コリジョン球の押し出し付き）をシミュレーションする。</summary>
    public static IReadOnlyList<DccSpringChainFrame> SimulateSpringChains(DccCharacterLookRecipe Recipe,Vector3 RootVelocity,int FrameCount=45){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Frames=new List<DccSpringChainFrame>();
        var Dt=1f/TickRate;
        var ColliderCenter=new Vector3(0f,1.25f,0.06f);

        foreach(var Chain in Recipe.SpringChains){
            var Segs=Math.Clamp(Chain.SegmentCount,2,8);
            var SegLen=0.14f;
            var AnchorY=Chain.ChainName=="Hair"?1.58f:Chain.ChainName=="Cape"?1.38f:0.92f;
            var AnchorZ=Chain.ChainName=="Hair"?-0.08f:Chain.ChainName=="Cape"?-0.14f:-0.05f;
            var Pos=new Vector3[Segs];
            var Vel=new Vector3[Segs];
            for(var I=0;I<Segs;I++){
                Pos[I]=new Vector3(0f,AnchorY-I*SegLen,AnchorZ-I*0.02f);
            }

            for(var Tick=0;Tick<Math.Max(1,FrameCount);Tick++){
                var Sway=MathF.Sin(Tick*0.18f)*0.18f;
                Pos[0]=new Vector3(0f,AnchorY,AnchorZ);
                for(var I=1;I<Segs;I++){
                    var Rest=Pos[I-1]+new Vector3(0f,-SegLen,-0.02f);
                    var Force=(Rest-Pos[I])*Chain.Stiffness
                        +new Vector3(Sway,-9.8f*Chain.GravityScale*0.08f,-RootVelocity.Z*0.65f);
                    Vel[I]=(Vel[I]+Force*Dt)*Math.Clamp(Chain.Damping,0.5f,0.98f);
                    Pos[I]+=Vel[I]*Dt;

                    // 長さ拘束
                    var Delta=Pos[I]-Pos[I-1];
                    var Len=Delta.Length();
                    if(Len>1e-5f){Pos[I]=Pos[I-1]+Delta*(SegLen/Len);}

                    // 胴体コリジョン球からの貫通押し出し
                    var ToNode=Pos[I]-ColliderCenter;
                    var Dist=ToNode.Length();
                    if(Dist<Chain.ColliderRadiusMeters&&Dist>1e-5f){
                        Pos[I]=ColliderCenter+ToNode*(Chain.ColliderRadiusMeters/Dist);
                    }
                }
                Frames.Add(new DccSpringChainFrame(Tick,Chain.ChainName,[..Pos]));
            }
        }
        return Frames;
    }
}
