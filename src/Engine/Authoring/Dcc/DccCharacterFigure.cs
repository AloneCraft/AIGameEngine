using System.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>絵の、幅・高さ・画素（青・緑・赤・不透明度）。</summary>
public readonly record struct DccDecodedImage(int Width,int Height,byte[] Pixels);

/// <summary>
/// 道具の画面で動くキャラクター。骨・表情・衣装・髪・布を、ゲームと同じ計算で進めて描く。
/// </summary>
public sealed class DccCharacterFigure{
    private readonly DccCharacterModel Model;
    private readonly DccCharacterPoser? Poser;
    private readonly DccBodyMeasure? Body;
    private readonly Vector3[][] Colors;
    private readonly Vector3[][] Places;
    private readonly Vector3[][] Normals;
    private Matrix4x4[] Joints=[];
    private Matrix4x4[] Palette=[];
    private DccCharacterLookRecipe? Look;
    private readonly List<(int Joint,IReadOnlyList<DccCharacterPart> Parts,Vector3[][] Colors)> Carried=[];
    private readonly List<(GarmentSimulation Cloth,Vector3 Color,int[] Corners)> Cloths=[];
    private Hair HairSettings;
    private HairSimulation? HairMotion;
    private Matrix4x4 HairPlace;
    private bool HairPlaced;
    private int[] HairCorners=[];
    private float BlinkClock;

    public DccCharacterModel Shape=>this.Model;
    /// <summary>決まった名前の骨があり、動かせる。</summary>
    public bool CanMove=>this.Poser!=null;
    public float Travelled{get;private set;}

    /// <param name="Decode">色の絵を読む。null なら、材質の色だけを使う。</param>
    public DccCharacterFigure(DccCharacterModel Model,Func<byte[],DccDecodedImage?>? Decode=null){
        this.Model=Model??throw new ArgumentNullException(nameof(Model));
        this.Colors=Paint(Model,Decode);
        this.Places=[..Model.Parts.Select(static Part=>(Vector3[])Part.Positions.Clone())];
        this.Normals=[..Model.Parts.Select(static Part=>(Vector3[])Part.Normals.Clone())];
        if(DccCharacterPoser.Fits(Model.Skeleton)){
            this.Poser=new(Model.Skeleton!);
            this.Body=DccBodyMeasure.Of(Model);
        }
        if(Model.Skeleton is {} Skeleton){
            this.Joints=Skeleton.RestModel();
            this.Palette=Skeleton.Palette(this.Joints);
        }
    }

    private static Vector3[][] Paint(DccCharacterModel Model,Func<byte[],DccDecodedImage?>? Decode)=>[..Model.Parts.Select(Part=>{
        var Color=new Vector3(Part.Color.X,Part.Color.Y,Part.Color.Z);
        var Result=new Vector3[Part.Positions.Length];
        Array.Fill(Result,Color);
        if(Part.Image==null||Part.Uvs==null||Decode?.Invoke(Part.Image) is not {} Image||Image.Width<=0||Image.Height<=0){return Result;}
        for(var Vertex=0;Vertex<Result.Length;Vertex++){
            var Uv=Part.Uvs[Vertex];
            var Column=Math.Clamp((int)((Uv.X-MathF.Floor(Uv.X))*Image.Width),0,Image.Width-1);
            var Row=Math.Clamp((int)((Uv.Y-MathF.Floor(Uv.Y))*Image.Height),0,Image.Height-1);
            var At=(Row*Image.Width+Column)*4;
            static float Linear(byte Value)=>Value<=10?Value/255f/12.92f:MathF.Pow((Value/255f+0.055f)/1.055f,2.4f);
            Result[Vertex]*=new Vector3(Linear(Image.Pixels[At+2]),Linear(Image.Pixels[At+1]),Linear(Image.Pixels[At]));
        }
        return Result;
    })];

    /// <summary>衣装と揺れ物を作り直す。null なら外す。</summary>
    /// <param name="ReadModel">帽子や武器のモデルを、<c>Assets/…</c> の道から読む。</param>
    public void Dress(DccCharacterLookRecipe? Recipe,Func<string,DccCharacterModel> ReadModel){
        ArgumentNullException.ThrowIfNull(ReadModel);
        this.Look=Recipe;
        this.Carried.Clear();
        this.Cloths.Clear();
        this.HairMotion=null;
        this.HairPlaced=false;
        if(Recipe==null||this.Body is not {} Body){return;}
        var Outfit=Recipe.Outfit;
        this.Carry("Head",Outfit.HeadgearModel,()=>DccOutfitShapes.Headgear(Outfit,Body),ReadModel);
        this.Carry("RightHand",Outfit.WeaponModel,()=>DccOutfitShapes.Weapon(Outfit,Body),ReadModel);
        var (Primary,Accent)=(DccOutfitShapes.ReadColor(Outfit.PrimaryHex),DccOutfitShapes.ReadColor(Outfit.AccentHex));
        // 内側の布から順に着せる。
        if(Recipe.Chain("Skirt") is {} Skirt){this.Wear(DccOutfitShapes.Skirt(Skirt,Body),Accent);}
        if(Recipe.Chain("Cape") is {} Cape){this.Wear(DccOutfitShapes.Cape(Cape,Body),Primary);}
        if(Recipe.Chain("Hair") is {} Hair){
            this.HairSettings=DccHairShape.Settings(Hair,"",Strands:1800);
            this.HairMotion=new(in this.HairSettings,DccHairShape.Build(Hair,Body,DccOutfitShapes.HeadgearShape(Outfit)));
            this.HairCorners=[..this.HairMotion.Strips.Mesh.Indices.Select(static Index=>(int)Index)];
        }
    }

    private void Wear(ClothGarment Garment,Vector3 Color){
        var Cloth=new GarmentSimulation(Garment);
        this.Cloths.Add((Cloth,Color,[..Garment.Indices.Select(static Index=>(int)Index)]));
    }

    private void Carry(string Joint,string ModelPath,Func<IReadOnlyList<DccMeshPart>> Make,Func<string,DccCharacterModel> ReadModel){
        IReadOnlyList<DccCharacterPart> Parts;
        if(ModelPath.Length>0){Parts=ReadModel(ModelPath).Parts;}
        else{
            Parts=[..Make().Select(static Part=>{
                var Corners=(int[])Part.Mesh.Indices.Clone();
                for(var Corner=0;Corner<Corners.Length;Corner+=3){(Corners[Corner+1],Corners[Corner+2])=(Corners[Corner+2],Corners[Corner+1]);}
                return new DccCharacterPart{
                    Material=Part.Name,Color=new(Part.LinearColor,1f),Indices=Corners,Positions=Array.ConvertAll(Part.Mesh.Positions,static Value=>new Vector3(Value.X,Value.Y,-Value.Z)),
                    Normals=Array.ConvertAll(Part.Mesh.Normals,static Value=>new Vector3(Value.X,Value.Y,-Value.Z))
                };
            })];
        }
        if(Parts.Count==0){return;}
        this.Carried.Add((this.Model.Skeleton!.IndexOf(Joint),Parts,[..Parts.Select(static Part=>Enumerable.Repeat(new Vector3(Part.Color.X,Part.Color.Y,Part.Color.Z),Part.Positions.Length).ToArray())]));
    }

    /// <param name="Speed">前へ進む速さ（m/s）。体は絵の真ん中に置いたまま、床と風が流れる。</param>
    public void Advance(DccPoseFrame? Pose,float Seconds,float Speed){
        Seconds=Math.Clamp(Seconds,0f,0.1f);
        this.Travelled+=Speed*Seconds;
        this.BlinkClock+=Seconds;
        if(this.Model.Skeleton is not {} Skeleton){return;}
        if(this.Poser!=null&&Pose!=null){
            this.Poser.Solve(Pose);
            this.Joints=Skeleton.ToModel(this.Poser.Translations,this.Poser.Rotations);
            this.Palette=Skeleton.Palette(this.Joints);
        }
        var Moved=Matrix4x4.CreateTranslation(0f,0f,-Speed*Seconds);
        GarmentSimulation[] Worn=[..this.Garments];
        for(var Index=0;Index<Worn.Length;Index++){Worn[Index].Advance(this.Palette,in Moved,Seconds,new(0f,-9.81f,0f),Vector3.Zero,[],Worn.AsSpan(0,Index));}
        if(this.HairMotion is {} Strands&&this.Body is {} Body){
            var Place=Matrix4x4.CreateTranslation(Body.HeadCenter)*this.Palette[Skeleton.IndexOf("Head")];
            Matrix4x4.Invert(Place,out var Back);
            var Shift=this.HairPlaced?this.HairPlace*Moved*Back:Matrix4x4.Identity;
            this.HairPlace=Place;
            this.HairPlaced=true;
            Strands.Advance(in Shift,in Back,Seconds,in this.HairSettings);
        }
    }

    /// <summary>表情の強さ。まばたきを含む。</summary>
    private float ExpressionOf(string Name){
        if(this.Look is not {} Recipe){return 0f;}
        var Face=Recipe.Expression;
        var Blink=Recipe.AutoBlink?Math.Max(0f,1f-MathF.Abs(this.BlinkClock%3.6f-3.5f)/0.08f):0f;
        return Name switch{
            "Joy"=>Face.Joy,"Anger"=>Face.Anger,"Sad"=>Face.Sad,"Surprise"=>Face.Surprise,"Blink"=>Math.Max(Face.Blink,Blink),"MouthOpen"=>Face.MouthOpen,_=>0f
        };
    }

    /// <summary>今の姿勢と表情での、全部の頂点の場所。</summary>
    private void ApplyPose(){
        var Names=this.Model.MorphNames;
        (string? Name,float Weight)[] Mixed=[..DccSampleBody.Expressions.Select(Expression=>(this.Look?.MorphOf(Expression,Names),this.ExpressionOf(Expression))).Where(static Entry=>Entry.Item1!=null&&Entry.Item2!=0f)];
        for(var Index=0;Index<this.Model.Parts.Count;Index++){
            var Part=this.Model.Parts[Index];
            var (Places,Normals)=(this.Places[Index],this.Normals[Index]);
            Part.Positions.CopyTo(Places,0);
            foreach(var (Name,Weight) in Mixed){
                if(Part.Morphs.FirstOrDefault(Morph=>Morph.Name==Name) is not {} Morph){continue;}
                for(var Vertex=0;Vertex<Places.Length;Vertex++){Places[Vertex]+=Morph.Offsets[Vertex]*Weight;}
            }
            if(Part.Weights.Length==0){continue;}
            for(var Vertex=0;Vertex<Places.Length;Vertex++){
                var (Place,Normal)=(Vector3.Zero,Vector3.Zero);
                for(var Slot=Vertex*4;Slot<Vertex*4+4;Slot++){
                    var Weight=Part.Weights[Slot];
                    if(Weight<=0f){continue;}
                    ref var Matrix=ref this.Palette[Part.Joints[Slot]];
                    Place+=Vector3.Transform(Places[Vertex],Matrix)*Weight;
                    Normal+=Vector3.TransformNormal(Part.Normals[Vertex],Matrix)*Weight;
                }
                Places[Vertex]=Place;
                Normals[Vertex]=Normal.LengthSquared()>1e-12f?Vector3.Normalize(Normal):Vector3.UnitY;
            }
        }
    }

    public void Draw(DccPreviewCanvas Canvas,bool ShowBones){
        ArgumentNullException.ThrowIfNull(Canvas);
        this.ApplyPose();
        for(var Index=0;Index<this.Model.Parts.Count;Index++){
            var Part=this.Model.Parts[Index];
            if(this.Look is {ClothesMaterial.Length:>0} Recipe&&Recipe.ClothesMaterial==Part.Material){
                Canvas.Draw(this.Places[Index],this.Normals[Index],Part.Indices,DccOutfitShapes.ReadColor(Recipe.Outfit.PrimaryHex));
                continue;
            }
            Canvas.Draw(this.Places[Index],this.Normals[Index],Part.Indices,Vector3.One,this.Colors[Index]);
        }
        foreach(var (Joint,Parts,Colors) in this.Carried){
            // 関節の向きがどうであっても、体の形と同じように動かす。
            var Place=Matrix4x4.CreateTranslation(this.Body!.JointAt(this.Model.Skeleton!.Names[Joint]))*this.Palette[Joint];
            for(var Index=0;Index<Parts.Count;Index++){
                Canvas.Draw(Array.ConvertAll(Parts[Index].Positions,Value=>Vector3.Transform(Value,Place)),Array.ConvertAll(Parts[Index].Normals,Value=>Vector3.TransformNormal(Value,Place)),Parts[Index].Indices,Vector3.One,Colors[Index]);
            }
        }
        foreach(var (Cloth,Color,Corners) in this.Cloths){
            Canvas.Draw(Array.ConvertAll(Cloth.Vertices,static Vertex=>Vertex.Position),Array.ConvertAll(Cloth.Vertices,static Vertex=>Vertex.Normal),Corners,Color);
        }
        if(this.HairMotion is {} Strands&&this.HairPlaced){
            var Place=this.HairPlace;
            Matrix4x4.Invert(Place,out var Back);
            Strands.Write(Vector3.Transform(Canvas.Eye,Back),in this.HairSettings);
            Canvas.Draw(Array.ConvertAll(Strands.Strips.Vertices,Vertex=>Vector3.Transform(Vertex.Position,Place)),Array.ConvertAll(Strands.Strips.Vertices,Vertex=>Vector3.TransformNormal(Vertex.Normal,Place)),
                this.HairCorners,DccOutfitShapes.ReadColor(this.Look!.HairHex));
        }
        if(!ShowBones||this.Model.Skeleton is not {} Skeleton){return;}
        // 線の太さは、絵の画素数が増えても同じに見えるようにする。
        var Thick=Math.Max(1f,Canvas.Height/500f);
        for(var Joint=0;Joint<this.Joints.Length;Joint++){
            if(Skeleton.Parents[Joint]>=0){Canvas.Line(this.Joints[Skeleton.Parents[Joint]].Translation,this.Joints[Joint].Translation,new(0.9f,0.6f,0.1f),2f*Thick,Front:true);}
        }
        foreach(var Joint in this.Joints){Canvas.Line(Joint.Translation,Joint.Translation,new(0.2f,0.9f,0.8f),5f*Thick,Front:true);}
    }

    /// <summary>着ている布。内側から順に並ぶ。</summary>
    internal IEnumerable<GarmentSimulation> Garments=>this.Cloths.Select(static Entry=>Entry.Cloth);

    /// <summary>揺れ物の、今の場所の合計。試験で、本当に動いたかを見る。</summary>
    internal float SwingSum=>this.Cloths.Sum(static Entry=>{
        var Sum=0f;
        foreach(var Point in Entry.Cloth.Points){Sum+=Point.Z;}
        return Sum;
    });

    internal Matrix4x4 JointMatrix(string Name)=>this.Joints[this.Model.Skeleton!.IndexOf(Name)];
}
