using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>材質プレビューの背景。</summary>
internal enum MaterialBackdrop{Studio,Checker,Dark}

/// <summary>
/// 材質の球と背景を、表示する大きさの BGRA の絵にする。
/// 球の縁、トゥーンの段の境目、床の線は、1 ドットの中で占める割合で混ぜて、階段状にしない。
/// </summary>
internal static class MaterialPreviewImage{
    private const float Horizon=0.62f;
    private static readonly Vector3 Light=Vector3.Normalize(new Vector3(0.45f,0.68f,0.58f));
    private static readonly Vector3 Half=Vector3.Normalize(Light+Vector3.UnitZ);

    internal static float Radius(int Width,int Height)=>Math.Min(Width,Height)*0.41f;

    /// <param name="Surface">材質レシピの代わりに表面を決める（ノード図）。第 2 引数は球の上の UV。指定すると、トゥーンの段は使わない。</param>
    /// <param name="Post">線形の色を画面に出す色にする後処理。引数は色、画面の中の位置（0～1）、行の番号。</param>
    internal static void Render(DccMaterialRecipe Recipe,MaterialBackdrop Backdrop,int Width,int Height,byte[] Bgra,
        Func<DccSurfaceSample,Vector2,DccEvaluatedSurface>? Surface=null,Func<Vector3,Vector2,int,Vector3>? Post=null){
        var Radius=MaterialPreviewImage.Radius(Width,Height);
        var CenterX=Width*0.5f;
        var CenterY=Height*0.5f;
        Parallel.For(0,Height,Y=>{
            for(var X=0;X<Width;X++){
                var Px=X+0.5f;
                var Py=Y+0.5f;
                var Color=Behind(Backdrop,Px,Py,Width,Height,Radius);
                var Dx=(Px-CenterX)/Radius;
                var Dy=(CenterY-Py)/Radius;
                var Cover=Math.Clamp(0.5f-(MathF.Sqrt(Dx*Dx+Dy*Dy)-1f)*Radius,0f,1f);
                if(Post is null){
                    if(Cover>0f){Color=Vector3.Lerp(Color,Display(Shade(Recipe,Surface,Dx,Dy,1f/Radius)),Cover);}
                }else{
                    // 後処理は線形の色にかける。背景も線形に戻してから混ぜる。
                    Color=Linear(Color);
                    if(Cover>0f){Color=Vector3.Lerp(Color,Shade(Recipe,Surface,Dx,Dy,1f/Radius),Cover);}
                    Color=Post(Color,new Vector2(Px/Width,Py/Height),Y);
                }
                var At=(Y*Width+X)*4;
                Bgra[At]=Byte(Color.Z);
                Bgra[At+1]=Byte(Color.Y);
                Bgra[At+2]=Byte(Color.X);
                Bgra[At+3]=255;
            }
        });
    }

    private static byte Byte(float Value)=>(byte)Math.Clamp(Value*255f+0.5f,0f,255f);

    private static Vector3 Display(Vector3 Linear){
        var Shown=Vector3.Clamp(Linear,Vector3.Zero,Vector3.One);
        return new(MathF.Pow(Shown.X,1f/2.2f),MathF.Pow(Shown.Y,1f/2.2f),MathF.Pow(Shown.Z,1f/2.2f));
    }

    private static Vector3 Linear(Vector3 Shown)=>new(MathF.Pow(Shown.X,2.2f),MathF.Pow(Shown.Y,2.2f),MathF.Pow(Shown.Z,2.2f));

    private static Vector3 Normal(float X,float Y){
        var Length=MathF.Sqrt(X*X+Y*Y);
        if(Length>1f){
            X/=Length;
            Y/=Length;
        }
        return Vector3.Normalize(new Vector3(X,Y,MathF.Sqrt(MathF.Max(0f,1f-X*X-Y*Y))+0.0001f));
    }

    private static float Lit(Vector3 Normal)=>Math.Clamp(Vector3.Dot(Normal,Light),0f,1f);

    /// <summary>球の上の 1 点の色。戻り値は線形の色。</summary>
    private static Vector3 Shade(DccMaterialRecipe Recipe,Func<DccSurfaceSample,Vector2,DccEvaluatedSurface>? Graph,float Dx,float Dy,float Pixel){
        var Surface=Normal(Dx,Dy);
        var R2=Math.Min(1f,Dx*Dx+Dy*Dy);
        var Ao=Math.Clamp(0.4f+Surface.Y*0.35f+Surface.Z*0.25f,0f,1f);
        var Sample=new DccSurfaceSample(Math.Clamp(R2*0.943f,0f,1f),Ao,Surface);
        var Eval=Graph is null?DccMaterialCompiler.EvaluateCpu(Recipe,Sample):Graph(Sample,new Vector2(0.5f+Dx*0.453f,0.5f-Dy*0.453f));
        var NdL=Lit(Surface);
        if(Graph is null&&Recipe.ToonSteps>0){
            // 隣のドットまでの明るさの差を幅にして、段の境目だけを 2 つの段の間の色にする。
            var Across=MathF.Abs(Lit(Normal(Dx+Pixel,Dy))-NdL)+MathF.Abs(Lit(Normal(Dx,Dy-Pixel))-NdL);
            return Eval.LinearColor*Banded(Recipe.ToonSteps,NdL,Math.Max(Across,0.0001f))+Eval.EmissiveLinear;
        }
        var Power=8f+(96f-8f)*(1f-Eval.Roughness);
        var Spec=MathF.Pow(Math.Clamp(Vector3.Dot(Surface,Half),0f,1f),Power)*(0.25f+Eval.Metallic*0.75f);
        return Eval.LinearColor*(0.22f+NdL*0.78f)+new Vector3(Spec)+Eval.EmissiveLinear;
    }

    /// <summary>ゲームの材質と同じ境目と色で塗り分ける。</summary>
    private static Vector3 Banded(int Steps,float Value,float Wide){
        float Above(float Edge)=>Math.Clamp((Value-Edge)/Wide+0.5f,0f,1f);
        var Shade=DccToonBands.Shadow;
        if(Steps>=3){Shade=Vector3.Lerp(DccToonBands.Deep,DccToonBands.Shadow,Above(DccToonBands.DeepEdge));}
        return Vector3.Lerp(Shade,Vector3.One,Above(DccToonBands.ShadowEdge(Steps)));
    }

    private static Vector3 Rgb(int R,int G,int B)=>new Vector3(R,G,B)/255f;

    private static Vector3 Behind(MaterialBackdrop Backdrop,float X,float Y,int Width,int Height,float Radius){
        if(Backdrop==MaterialBackdrop.Dark){return Rgb(18,16,20);}
        if(Backdrop==MaterialBackdrop.Checker){
            var Cell=Math.Max(8,Math.Min(Width,Height)/24);
            if(((int)X/Cell+(int)Y/Cell)%2==0){return Rgb(96,96,100);}
            return Rgb(132,132,136);
        }
        var Line=Height*Horizon;
        var Below=Math.Clamp(Y-Line+0.5f,0f,1f);
        var Sky=Vector3.Lerp(Rgb(50,60,80),Rgb(140,150,166),Math.Clamp(Y/Line,0f,1f));
        if(Below<=0f){return Sky;}
        var Depth=Math.Max(Y-Line,0.5f);
        var Near=Math.Clamp(Depth/(Height-Line),0f,1f);
        var Floor=Vector3.Lerp(Rgb(104,102,100),Rgb(46,45,46),MathF.Sqrt(Near));
        // 床の格子。遠くは線がドットより細かくなるので、薄くして消す。
        var Scale=Height*0.16f;
        var Across=(X-Width*0.5f)/Depth*(Height-Line)/Scale;
        var Away=(Height-Line)/Depth*1.6f;
        var Grid=Math.Max(
            GridLine(Across,(Height-Line)/Depth/Scale),
            GridLine(Away,(Height-Line)*1.6f/(Depth*Depth)));
        Floor=Vector3.Lerp(Floor,Rgb(150,152,158),Grid*Math.Clamp(Near*3f,0f,1f)*0.55f);
        var ShadowX=(X-Width*0.5f)/(Radius*0.95f);
        var ShadowY=(Y-(Height*0.5f+Radius*1.04f))/(Radius*0.16f);
        var Shadow=Math.Clamp(1f-(ShadowX*ShadowX+ShadowY*ShadowY),0f,1f);
        Floor*=1f-Shadow*0.55f;
        return Vector3.Lerp(Sky,Floor,Below);
    }

    /// <param name="Value">格子の座標。整数の所に線がある。</param>
    /// <param name="Step">1 ドット進むと座標がどれだけ変わるか。</param>
    private static float GridLine(float Value,float Step){
        var Far=MathF.Abs(Value-MathF.Round(Value))/Math.Max(Step,0.000001f);
        return Math.Clamp(1.1f-Far,0f,1f)*Math.Clamp(1.5f-Step*4f,0f,1f);
    }
}
