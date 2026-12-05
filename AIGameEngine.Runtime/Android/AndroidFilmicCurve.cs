using System.Numerics;
namespace AIGameEngine.Runtime.Android;
internal static class AndroidFilmicCurve{
    internal const int Side=65;
    private const float Slope=.88f,ToeScale=.45f,ShoulderScale=.78f;
    private const float Bt=.18f/ToeScale-1;
    private static readonly float ToeMatch=MathF.Log10(.18f)-.5f*MathF.Log((1+Bt)/(1-Bt))*ToeScale/Slope;
    private static readonly float StraightMatch=ToeScale/Slope-ToeMatch;
    private static readonly float ShoulderMatch=.26f/Slope-StraightMatch;
    private static readonly Vector3 Luminance=new(.2722287168f,.6740817658f,.0536895174f);
    internal static byte[]Create(){
        var Table=new byte[Side*Side*Side*4];
        Span<float>Linear=stackalloc float[Side];
        for(var I=0;I<Side;I++){
            Linear[I]=(MathF.Pow(2,16f*I/(Side-1))-1)/256;
        }
        var Offset=0;
        for(var B=0;B<Side;B++){
            for(var G=0;G<Side;G++){
                for(var R=0;R<Side;R++){
                    var Color=Filmic(Linear[R],Linear[G],Linear[B]);
                    Table[Offset++]=ToSrgbByte(Color.X);
                    Table[Offset++]=ToSrgbByte(Color.Y);
                    Table[Offset++]=ToSrgbByte(Color.Z);
                    Table[Offset++]=255;
                }
            }
        }
        return Table;
    }
    // Studio とブラウザーと同じ AP1 フィルム調カーブを表示色の表にする。
    private static Vector3 Filmic(float R,float G,float B){
        var Ap1=R*new Vector3(.6131324224f,.0701243808f,.0205876575f)
            +G*new Vector3(.3395380158f,.9163940113f,.1095745716f)
            +B*new Vector3(.047416696f,.013451524f,.869785404f);
        var Luma=Vector3.Dot(Ap1,Luminance);
        var Chroma=Ap1/MathF.Max(Luma,1e-10f)-Vector3.One;
        var Expansion=(1-float.Exp2(-4*Chroma.LengthSquared()))*(1-float.Exp2(-4*Luma*Luma));
        var Wide=Ap1.X*new Vector3(1.3702837053f,-.0832629592f,-.0257467580f)
            +Ap1.Y*new Vector3(-.3292409064f,1.0970272621f,-.0986347670f)
            +Ap1.Z*new Vector3(-.0637177844f,-.0108735443f,1.2037379763f);
        var Expanded=Vector3.Lerp(Ap1,Wide,Expansion);
        var Corrected=Vector3.Max(Expanded+(new Vector3(Expanded.Z)-Expanded)*new Vector3(.0368163733f,.1015235202f,0),Vector3.Zero);
        var Working=Vector3.Lerp(new(Vector3.Dot(Corrected,Luminance)),Corrected,.96f);
        var Tone=new Vector3(Channel(Working.X),Channel(Working.Y),Channel(Working.Z));
        Tone=Vector3.Max(Vector3.Lerp(new(Vector3.Dot(Tone,Luminance)),Tone,.93f),Vector3.Zero);
        Tone+=(Tone-new Vector3(Tone.Z))*new Vector3(.0392231289f,.1222005744f,0);
        var Linear=Tone.X*new Vector3(1.7048586763f,-.1300768242f,-.0239640729f)
            +Tone.Y*new Vector3(-.6217160219f,1.1407357748f,-.1289755083f)
            +Tone.Z*new Vector3(-.0832993717f,-.0105598017f,1.1530140189f);
        return Vector3.Clamp(Linear,Vector3.Zero,Vector3.One);
    }
    private static float Channel(float Linear)=>Evaluate(Math.Clamp(MathF.Log10(MathF.Max(Linear,1e-6f)),-6,3));
    private static byte ToSrgbByte(float Linear){
        float Srgb;
        if(Linear<=.0031308f){
            Srgb=12.92f*Linear;
        }else{
            Srgb=1.055f*MathF.Pow(Linear,1f/2.4f)-.055f;
        }
        return(byte)MathF.Round(255*Srgb);
    }
    private static float Evaluate(float Log){
        var Straight=Slope*(Log+StraightMatch);
        var Toe=Straight;
        if(Log<ToeMatch){
            Toe=2*ToeScale/(1+MathF.Exp((-2*Slope/ToeScale)*(Log-ToeMatch)));
        }
        var Shoulder=Straight;
        if(Log>ShoulderMatch){
            Shoulder=1.04f-2*ShoulderScale/(1+MathF.Exp((2*Slope/ShoulderScale)*(Log-ShoulderMatch)));
        }
        var T=1-Math.Clamp((Log-ToeMatch)/(ShoulderMatch-ToeMatch),0,1);
        return Toe+(Shoulder-Toe)*(3-2*T)*T*T;
    }
}
