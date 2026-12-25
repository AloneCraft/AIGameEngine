using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.ShaderArtifacts;

namespace CSharpGameEngine.Drawing.Tests;

/// <summary>
/// トゥーンの影と輪郭線。太陽は、正面から当たると白い表面が 1 になる明るさ（π）で、基本色は 0.5 にそろえる。
/// 期待値は、画素を通る線と球の交点から手で計算する。
/// </summary>
public sealed class ToonSurfaceSpec {
    private static readonly Vector3 Base=new(0.5f);
    private static readonly Vector3 Shade=new(0.6f,0.4f,0.2f);
    private static readonly Vector3 Line=new(0.2f,0.05f,0.4f);
    private static readonly Vector3 Up=Vector3.Normalize(new(0.6f,0.5f,0.62f));
    private static readonly StageToon Tones=new(){ ShadowColor=Shade };
    private static readonly Shape Ball=Shape.Sphere();

    private static Prop Sphere(StageSurface?Surface)=>new(Ball,Matrix4x4.Identity,Surface);

    /// <summary>線が、原点を中心とする球に最初に当たる点。</summary>
    private static Vector3?Hit(Stage Stage,int X,int Y,float Radius=1f){
        var (From,Along)=Stage.Ray(X,Y);
        var Middle=-Vector3.Dot(From,Along);
        var Inside=Radius*Radius-(From+Along*Middle).LengthSquared();
        if(Inside<0f){ return null; }
        return From+Along*(Middle-MathF.Sqrt(Inside));
    }

    /// <summary>球の外側の縁までの、画面でのおよその距離[画素]。外なら正。</summary>
    private static float PixelsOutside(Stage Stage,int X,int Y,float Radius,float Depth){
        var (From,Along)=Stage.Ray(X,Y);
        return ((From-Along*Vector3.Dot(From,Along)).Length()-Radius)/Stage.PixelMeters(Depth);
    }

    /// <summary>球の内側の画素を全部調べ、<paramref name="Expected"/> と違う点の数と、調べた点の数を返す。境目の近くは null を返して省く。</summary>
    private static (int Wrong,int Checked)Compare(Stage Stage,StagePicture Picture,Func<Vector3,Vector3?>Expected,float Tolerance=0.004f){
        var (Wrong,Checked)=(0,0);
        foreach(var (X,Y) in StagePicture.Pixels()){
            if(Hit(Stage,X,Y,0.985f) is null||Hit(Stage,X,Y) is not{ }Point||Expected(Point) is not{ }Color){ continue; }
            Checked++;
            if(!StagePicture.Near(Picture.At(X,Y),Color,Tolerance)){ Wrong++; }
        }
        return (Wrong,Checked);
    }

    private static void AssertSame(Stage Stage,StagePicture Picture,Func<Vector3,Vector3?>Expected,float Tolerance=0.004f){
        var (Wrong,Checked)=Compare(Stage,Picture,Expected,Tolerance);
        Assert.True(Checked>5000,$"調べた点が {Checked} しかない。");
        Assert.True(Wrong==0,$"{Checked} 点のうち {Wrong} 点が、手計算と違う。");
    }

    [Fact]public void Translate(){
        {
            //Stage の全部の入口が、Direct3D 用に翻訳できるとき
            var Entries=ShaderArtifactAbi.GetEntries(ShaderArtifactTargetKind.Stage);
            Assert.Contains(Entries,static Entry=>Entry.LogicalName=="OutlineVSMain");
            Assert.Contains(Entries,static Entry=>Entry.LogicalName=="OutlinePSMain");
            Parallel.ForEach(Entries,new(){ MaxDegreeOfParallelism=2 },static Entry=>Assert.NotEmpty(StageShader.Dxil(Entry)));
        }
        {
            //材質の計算（.cgesurface）が、同じシェーダーの続きとして翻訳できるとき
            const string Text="void MaterialSurface(MaterialInputs m,inout MaterialOutputs o){ o.BaseColor=m.Uv0.xyx; }";
            var Document=MaterialProgramDocument.Parse(Text);
            Assert.NotEmpty(StageShader.DxilOf("#define PROGRAM_VERTEX 1\n"+Document.Compose(StageShader.Source,Text),"ProgramVSMain","vs_6_0"));
            Assert.NotEmpty(StageShader.DxilOf(Document.Compose(StageShader.Source,Text),"ProgramPSMain","ps_6_0"));
        }
    }

    [Fact]public void Unused(){
        Stage Stage=new(){ Sun=Up,SunShadow=true,Ambient=new(0.1f),FogDensity=0.02f,FogColor=new(0.3f) };
        {
            //トゥーンも輪郭線も使わない特別な表面が、普通の表面と同じ絵になるとき。真横を向いた縁は、特別な表面だけが裏の面を捨てるので省く
            var Plain=StagePicture.Draw(Stage,Sphere(null) with{ Roughness=0.4f });
            var Special=StagePicture.Draw(Stage,Sphere(new()) with{ Roughness=0.4f });
            Assert.All(StagePicture.Pixels().Where(At=>Hit(Stage,At.X,At.Y,0.985f) is not null),At=>Assert.Equal(Plain.EncodedAt(At.X,At.Y),Special.EncodedAt(At.X,At.Y)));
        }
        {
            //クリアコートと回り込む光の表面が、この機能を加える前の絵と同じとき。影のぼかしと縁の丸めは GPU で違うので、影を使わず、縁を省く
            var Picture=StagePicture.Draw(Stage with{ SunShadow=false },Sphere(new(){ ClearCoat=0.8f,ClearCoatRoughness=0.1f,SubsurfaceWrap=0.6f,SubsurfaceColor=new(1f,0.35f,0.2f) }) with{ Roughness=0.4f });
            var Now=StagePicture.Pixels().Where(static At=>At.X%4==2&&At.Y%4==2).SelectMany(At=>{
                var Value=Picture.EncodedAt(At.X,At.Y);
                return new[]{ Value.X,Value.Y,Value.Z };
            }).ToArray();
            var Path=System.IO.Path.Combine(Root(),"tests","描画のテスト","見本","加える前の表面.bin");
            if(Environment.GetEnvironmentVariable("CGE_WRITE_REFERENCE")=="1"){ File.WriteAllBytes(Path,[..Now.SelectMany(static Value=>BitConverter.GetBytes((Half)Value))]); }
            var Before=File.ReadAllBytes(Path);
            Assert.Equal(Now.Length*2,Before.Length);
            var Inside=StagePicture.Pixels().Where(static At=>At.X%4==2&&At.Y%4==2).Select(At=>Hit(Stage,At.X,At.Y,0.985f) is not null).ToArray();
            Assert.True(Inside.Count(static Item=>Item)>500);
            Assert.All(Enumerable.Range(0,Now.Length).Where(Index=>Inside[Index/3]),Index=>Assert.Equal((float)BitConverter.ToHalf(Before,Index*2),Now[Index],0.02f));
        }
    }

    [Fact]public void Shadow(){
        {
            //境目の位置で、明るい所と影の 2 色だけに分かれるとき。環境の光は両方に同じだけ足される
            foreach(var Edge in new[]{ 0f,0.1f,0.5f }){
                Stage Stage=new(){ Sun=Up,Ambient=new(0.1f,0.2f,0.3f) };
                var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones with{ ShadowEdge=Edge,Blur=0f } }));
                AssertSame(Stage,Picture,Point=>{
                    var Facing=Vector3.Dot(Point,Up);
                    if(MathF.Abs(Facing-Edge)<0.01f){ return null; }
                    if(Facing>Edge){ return Base*(Vector3.One+Stage.Ambient); }
                    return Base*(Shade+Stage.Ambient);
                });
            }
        }
        {
            //粗さと金属の値が、段の色を変えないとき
            Stage Stage=new(){ Sun=Up };
            var Rough=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones }));
            var Smooth=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones }) with{ Roughness=0.1f });
            Assert.All(StagePicture.Pixels(),At=>Assert.Equal(Rough.EncodedAt(At.X,At.Y),Smooth.EncodedAt(At.X,At.Y)));
        }
        {
            //ぼかしの幅の中だけが、2 色の間の色になるとき
            Stage Stage=new(){ Sun=Up };
            var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones with{ ShadowEdge=0.3f,Blur=0.2f } }));
            AssertSame(Stage,Picture,Point=>{
                var Amount=Math.Clamp((Vector3.Dot(Point,Up)-0.1f)/0.4f,0f,1f);
                return Base*Vector3.Lerp(Shade,Vector3.One,Amount*Amount*(3f-2f*Amount));
            },0.01f);
        }
        {
            //2 つ目の濃い影を加えると、影の中がもう 1 段に分かれるとき
            Stage Stage=new(){ Sun=Up };
            Vector3 Deep=new(0.1f,0.2f,0.3f);
            var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones with{ ShadowEdge=0.4f,Blur=0f,DeepEdge=-0.1f,DeepColor=Deep } }));
            AssertSame(Stage,Picture,Point=>{
                var Facing=Vector3.Dot(Point,Up);
                if(MathF.Abs(Facing-0.4f)<0.01f||MathF.Abs(Facing+0.1f)<0.01f){ return null; }
                if(Facing>0.4f){ return Base; }
                if(Facing>-0.1f){ return Base*Shade; }
                return Base*Deep;
            });
        }
    }

    [Fact]public void CastShadow(){
        Stage Stage=new(){ Sun=Up,SunShadow=true,Ambient=new(0.1f) };
        var Turn=Matrix4x4.CreateFromQuaternion(Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(Vector3.UnitY,Up)),MathF.Acos(Up.Y)));
        // 光に正対する、一辺 0.8 m の板。
        Prop Cover(float Distance,float Half)=>new(Shape.Plane(),Matrix4x4.CreateScale(Half)*Turn*Matrix4x4.CreateTranslation(Up*Distance),null){ ShadowOnly=true };
        {
            //すぐ近くの物が落とす影の中が、光から背いた所の影と同じ色になるとき
            var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones with{ ShadowEdge=0.2f,Blur=0f } }),Cover(1.6f,0.4f));
            AssertSame(Stage,Picture,Point=>{
                var Facing=Vector3.Dot(Point,Up);
                var Aside=(Point-Up*Facing).Length();
                if(MathF.Abs(Facing-0.2f)<0.12f||Aside is>0.25f and<0.8f&&Facing>0f){ return null; }
                if(Facing>0.2f&&Aside>0.8f){ return Base*1.1f; }
                return Base*(Shade+Stage.Ambient);
            });
        }
        {
            //遠くの屋根の下では、影の色で光らず、環境の光だけになるとき
            var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones,Outline=new(){ WidthMeters=0.05f,MaximumPixels=100f,Color=Line } }),Cover(8f,6f));
            AssertSame(Stage,Picture,static _=>Base*0.1f);
            Assert.InRange(Picture.Count(Line*0.1f),500,20000);
        }
        {
            //遠くにあっても、棒のような小さな物の影は、影の色になるとき。球を突き抜けて裏の影の中に写らない
            var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones with{ ShadowEdge=0.2f,Blur=0f } }),Cover(5f,0.3f));
            var Shades=0;
            AssertSame(Stage,Picture,Point=>{
                var Facing=Vector3.Dot(Point,Up);
                var Aside=(Point-Up*Facing).Length();
                if(MathF.Abs(Facing-0.2f)<0.12f||Aside is>0.2f and<0.6f&&Facing>0f){ return null; }
                if(Facing>0.2f&&Aside>0.6f){ return Base*1.1f; }
                Shades++;
                return Base*(Shade+Stage.Ambient);
            });
            Assert.True(Shades>2000);
        }
        {
            //屋根より遠くまでを近くの影とみなす材質では、影の色になるとき
            var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones with{ ShadowReach=12f } }),Cover(8f,6f));
            AssertSame(Stage,Picture,Point=>{
                return Base*(Shade+Stage.Ambient);
            });
        }
    }

    [Fact]public void Rim(){
        Vector3 Color=new(0.3f,0.2f,0.1f);
        StageSurface Surface=new(){ Toon=Tones with{ ShadowEdge=0f,Blur=0f,RimWidth=0.3f,RimColor=Color } };
        {
            //縁の幅の中だけに、その場所へ届く光と同じ割合の色が足されるとき
            Stage Stage=new(){ Sun=Vector3.UnitZ,Ambient=new(0.2f) };
            var Picture=StagePicture.Draw(Stage,Sphere(Surface));
            var Rims=0;
            AssertSame(Stage,Picture,Point=>{
                var Away=1f-Vector3.Dot(Point,Vector3.Normalize(Stage.Eye-Point));
                if(MathF.Abs(Away-0.7f)<0.02f||Point.Z<0.02f){ return null; }
                if(Away<0.7f){ return Base*1.2f; }
                Rims++;
                return Base*1.2f+Color*1.2f;
            });
            Assert.True(Rims>500);
        }
        {
            //光のない場所では、縁も光らないとき
            Stage Stage=new(){ SunLight=Vector3.Zero };
            AssertSame(Stage,StagePicture.Draw(Stage,Sphere(Surface)),static _=>Vector3.Zero);
        }
    }

    [Fact]public void Lamp(){
        //点の光も同じ段に分かれ、明るさは距離の 2 乗に反比例するとき
        Vector3 Place=new(2f,2f,3f);
        Stage Stage=new(){ SunLight=Vector3.Zero,Lamp=new(Place,100f),LampLight=new(30f) };
        var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones with{ ShadowEdge=0.2f,Blur=0f } }));
        AssertSame(Stage,Picture,Point=>{
            var Toward=Place-Point;
            var Facing=Vector3.Dot(Point,Vector3.Normalize(Toward));
            if(MathF.Abs(Facing-0.2f)<0.02f){ return null; }
            var Light=30f/MathF.PI/Toward.LengthSquared();
            if(Facing>0.2f){ return Base*Light; }
            return Base*Shade*Light;
        },0.01f);
    }

    /// <summary>球の輪郭線の画素を、手計算の輪と比べる。<paramref name="Width"/> は線の太さ[m]。境目から半画素の中は省く。</summary>
    private static void AssertRing(Stage Stage,StagePicture Picture,float Width,Vector3 Color){
        var Away=Stage.Eye.Length();
        var Depth=Away-1f/Away;
        // 縁に見える所までの、線からの距離は、球の半径と等しい。
        var (Wrong,Ring)=(0,0);
        foreach(var (X,Y) in StagePicture.Pixels()){
            var Inner=PixelsOutside(Stage,X,Y,1f,Depth);
            var Outer=PixelsOutside(Stage,X,Y,1f+Width,Depth);
            if(MathF.Abs(Inner)<0.6f||MathF.Abs(Outer)<0.6f){ continue; }
            var Drawn=!Picture.IsEmpty(X,Y)&&StagePicture.Near(Picture.At(X,Y),Color);
            var Expected=Inner>0f&&Outer<0f;
            if(Expected){ Ring++; }
            if(Drawn!=Expected||Outer>0f&&!Picture.IsEmpty(X,Y)){ Wrong++; }
        }
        Assert.True(Ring>50,$"輪の画素が {Ring} しかない。");
        Assert.True(Wrong==0,$"輪郭線の {Wrong} 画素が、手計算の輪と違う。");
    }

    [Fact]public void Outline(){
        StageSurface Surface(float Width,float Pixels)=>new(){ Toon=Tones,Outline=new(){ WidthMeters=Width,MaximumPixels=Pixels,Color=Line } };
        {
            //線の太さは長さで決まり、離れると画面では細くなるとき
            foreach(var Away in new[]{ 6f,12f }){
                Stage Stage=new(){ Eye=new(0f,0f,Away),Sun=Up };
                AssertRing(Stage,StagePicture.Draw(Stage,Sphere(Surface(0.08f,100f))),0.08f,Line);
            }
        }
        {
            //近づいても、画面での上限より太くならないとき
            Stage Stage=new(){ Sun=Up };
            AssertRing(Stage,StagePicture.Draw(Stage,Sphere(Surface(1f,3f))),3f*Stage.PixelMeters(6f-1f/6f),Line);
        }
        {
            //物を拡大しても、線の太さは変わらないとき
            Stage Stage=new(){ Sun=Up };
            var Small=new Prop(Ball with{ Vertices=[..Ball.Vertices.Select(static Vertex=>Vertex with{ Position=Vertex.Position*0.25f })] },Matrix4x4.CreateScale(4f),Surface(0.08f,100f));
            AssertRing(Stage,StagePicture.Draw(Stage,Small),0.08f,Line);
        }
        {
            //正投影のカメラのとき
            Stage Stage=new(){ Sun=Up,Orthographic=true };
            AssertRing(Stage,StagePicture.Draw(Stage,Sphere(Surface(0.08f,100f))),0.08f,Line);
            AssertRing(Stage,StagePicture.Draw(Stage,Sphere(Surface(1f,4f))),4f*Stage.PixelMeters(1f),Line);
        }
        {
            //トゥーンの影を使わない表面でも、線だけを引けるとき
            Stage Stage=new(){ Sun=Up };
            AssertRing(Stage,StagePicture.Draw(Stage,Sphere(new(){ Outline=new(){ WidthMeters=0.08f,MaximumPixels=100f,Color=Line } })),0.08f,Line);
        }
        {
            //抜いた所には、線も引かないとき。裏から見た板は、膨らませた裏の面だけが見える
            Stage Stage=new(){ Eye=new(0f,-6f,0.01f),Sun=-Vector3.UnitY };
            var Picture=StagePicture.Draw(Stage,new Prop(Shape.Plane(),Matrix4x4.Identity,Surface(0.02f,100f) with{ Blend=StageSurfaceBlend.Masked }){ ColorTexture=2 });
            var Drawn=StagePicture.Pixels().Where(At=>!Picture.IsEmpty(At.X,At.Y)).Select(At=>Stage.Ray(At.X,At.Y)).Select(static Ray=>(Ray.From-Ray.Along*(Ray.From.Y/Ray.Along.Y)).X).ToArray();
            Assert.True(Drawn.Length>3000);
            Assert.All(Drawn,static X=>Assert.True(X>-0.15f,$"抜いた側の {X} m に線がある。"));
        }
    }

    [Fact]public void OutlineOnBones(){
        //骨で曲げた形でも、体の縁のどこでも線が切れず、太さを超えて離れないとき
        Stage Stage=new(){ Sun=Up,Eye=new(0f,0f,10f) };
        var Straight=Shape.Capsule(0.35f);
        StageSurface Surface=new(){ Toon=Tones,Outline=new(){ WidthMeters=0.08f,MaximumPixels=100f,Color=Line } };
        foreach(var Angle in new[]{ 0f,0.6f,1.4f }){
            var Picture=StagePicture.Draw(Stage,new Prop(Straight.Bend(Angle),Matrix4x4.Identity,Surface));
            bool IsLine(int X,int Y)=>!Picture.IsEmpty(X,Y)&&StagePicture.Near(Picture.At(X,Y),Line);
            bool IsBody(int X,int Y)=>!Picture.IsEmpty(X,Y)&&!IsLine(X,Y);
            var Limit=(int)MathF.Ceiling(0.08f/Stage.PixelMeters(9.5f))+1;
            var (Gaps,Stray,Bodies)=(0,0,0);
            foreach(var (X,Y) in StagePicture.Pixels()){
                if(X<Limit||Y<Limit||X>=Stage.Size-Limit||Y>=Stage.Size-Limit){ continue; }
                if(IsBody(X,Y)){
                    Bodies++;
                    if(Picture.IsEmpty(X-1,Y)||Picture.IsEmpty(X+1,Y)||Picture.IsEmpty(X,Y-1)||Picture.IsEmpty(X,Y+1)){ Gaps++; }
                }
                if(IsLine(X,Y)){
                    var Found=false;
                    for(var Row=-Limit;Row<=Limit&&!Found;Row++){
                        for(var Column=-Limit;Column<=Limit&&!Found;Column++){ Found=IsBody(X+Column,Y+Row); }
                    }
                    if(!Found){ Stray++; }
                }
            }
            Assert.True(Bodies>2000,$"体の画素が {Bodies} しかない。");
            Assert.True(Gaps==0&&Stray==0,$"{Angle} ラジアン曲げると、線の切れ目が {Gaps}、離れた線が {Stray} 画素ある。");
        }
    }

    [Fact]public void Encoding(){
        Stage Stage=new(){ Sun=Up,SunLight=new(MathF.PI*2000f),Exposure=0.5f };
        StageSurface Surface=new(){ Toon=Tones with{ Blur=0f },Outline=new(){ WidthMeters=0.08f,MaximumPixels=100f,Color=Line } };
        var Picture=StagePicture.Draw(Stage,Sphere(Surface));
        var Projection=Stage.Camera().Depth.Projection;
        Vector3 Log(Vector3 Color)=>new(MathF.Log2(1f+256f*Color.X),MathF.Log2(1f+256f*Color.Y),MathF.Log2(1f+256f*Color.Z));
        var (Lit,Dark,Ring)=(0,0,0);
        foreach(var (X,Y) in StagePicture.Pixels()){
            if(Picture.IsEmpty(X,Y)){ continue; }
            {
                //深度が、カメラからの距離の対数になっているとき。線の深度は、膨らませた形の位置を指す
                var Distance=Picture.DistanceAt(X,Y);
                Assert.Equal(Projection.EncodeDepth(Distance),Picture.DepthAt(X,Y),2e-6f);
                var Place=(Stage.Eye+Stage.Ray(X,Y).Along*Distance).Length();
                if(StagePicture.Near(Picture.EncodedAt(X,Y),Log(Line*1000f),0.01f)){ Assert.InRange(Place,1.07f,1.082f); }else{ Assert.InRange(Place,0.997f,1.002f); }
            }
            {
                //1 より大きい明るさを、切り捨てずに対数で書いているとき
                var Value=Picture.EncodedAt(X,Y);
                if(StagePicture.Near(Value,Log(Base*1000f),0.01f)){ Lit++; }
                if(StagePicture.Near(Value,Log(Base*Shade*1000f),0.01f)){ Dark++; }
                if(StagePicture.Near(Value,Log(Line*1000f),0.01f)){ Ring++; }
            }
        }
        Assert.True(Lit>3000&&Dark>3000&&Ring>500,$"明るい所 {Lit}、影 {Dark}、線 {Ring}");
    }

    [Fact]public void Fog(){
        //霧が、影の段にも線にも 1 回だけ掛かるとき
        Stage Stage=new(){ Sun=Up,FogDensity=0.1f,FogColor=new(0.1f,0.3f,0.9f) };
        var Picture=StagePicture.Draw(Stage,Sphere(new(){ Toon=Tones with{ Blur=0f },Outline=new(){ WidthMeters=0.08f,MaximumPixels=100f,Color=Line } }));
        var (Lit,Dark,Ring)=(0,0,0);
        foreach(var (X,Y) in StagePicture.Pixels()){
            if(Picture.IsEmpty(X,Y)||Hit(Stage,X,Y) is{ }Point&&MathF.Abs(Vector3.Dot(Point,Up)-Tones.ShadowEdge)<0.01f){ continue; }
            var Amount=1f-MathF.Exp(-0.1f*Picture.DistanceAt(X,Y));
            var Value=Picture.At(X,Y);
            var (A,B,C)=(StagePicture.Near(Value,Vector3.Lerp(Base,Stage.FogColor,Amount)),StagePicture.Near(Value,Vector3.Lerp(Base*Shade,Stage.FogColor,Amount)),StagePicture.Near(Value,Vector3.Lerp(Line,Stage.FogColor,Amount)));
            Assert.True(A||B||C,$"({X},{Y}) の色 {Value} は、霧を 1 回掛けた 3 色のどれでもない。");
            if(A){ Lit++; }
            if(B){ Dark++; }
            if(C){ Ring++; }
        }
        Assert.True(Lit>3000&&Dark>3000&&Ring>500,$"明るい所 {Lit}、影 {Dark}、線 {Ring}");
    }

    private static string Root(){
        var Folder=new DirectoryInfo(AppContext.BaseDirectory);
        while(!File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){ Folder=Folder.Parent??throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。"); }
        return Folder.FullName;
    }
}
