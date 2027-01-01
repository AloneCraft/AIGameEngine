using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>道具の画面で、形を動かして見せるための小さな描き手。GPU を使わない。前後関係と、簡単な明暗だけを付ける。</summary>
public sealed class DccPreviewCanvas{
    private static readonly byte[] Display=MakeDisplay();
    private readonly float[] Depth;
    private Vector3[] Screen=[];
    private float[] Light=[];
    private Matrix4x4 View=Matrix4x4.Identity;
    private float Focal=1f;

    private byte[]? Background;

    public int Width{get;}
    public int Height{get;}
    /// <summary>青・緑・赤・不透明度の順。</summary>
    public byte[] Pixels{get;}

    public DccPreviewCanvas(int Width,int Height){
        this.Width=Math.Clamp(Width,16,4096);
        this.Height=Math.Clamp(Height,16,4096);
        this.Pixels=new byte[this.Width*this.Height*4];
        this.Depth=new float[this.Width*this.Height];
    }

    private static byte[] MakeDisplay(){
        var Result=new byte[1025];
        for(var Index=0;Index<Result.Length;Index++){
            var Value=Index/1024f;
            Result[Index]=(byte)MathF.Round(255f*(Value<=0.0031308f?Value*12.92f:1.055f*MathF.Pow(Value,1f/2.4f)-0.055f));
        }
        return Result;
    }

    private static byte Shown(float Linear)=>Display[(int)(Math.Clamp(Linear,0f,1f)*1024f)];

    public void Clear(){
        if(this.Background==null){
            this.Background=new byte[this.Pixels.Length];
            for(var Row=0;Row<this.Height;Row++){
                var Share=Row/(float)this.Height;
                for(var At=Row*this.Width*4;At<(Row+1)*this.Width*4;At+=4){
                    this.Background[At]=(byte)(26+14*Share);
                    this.Background[At+1]=(byte)(20+10*Share);
                    this.Background[At+2]=(byte)(20+10*Share);
                    this.Background[At+3]=255;
                }
            }
        }
        this.Background.CopyTo(this.Pixels,0);
        Array.Fill(this.Depth,float.MaxValue);
    }

    /// <param name="TurnDegrees">0 で正面。増やすと、見る人が左へ回る。</param>
    /// <param name="Tall">縦に収める高さ（m）。</param>
    public void Look(Vector3 Center,float TurnDegrees,float TiltDegrees,float Tall){
        const float Away=3.2f;
        var Distance=Tall*Away;
        this.View=Matrix4x4.CreateTranslation(-Center)*Matrix4x4.CreateRotationY(MathF.PI-TurnDegrees*MathF.PI/180f)*Matrix4x4.CreateRotationX(-TiltDegrees*MathF.PI/180f)*Matrix4x4.CreateTranslation(0f,0f,Distance);
        this.Focal=this.Height*Away;
    }

    /// <summary>見る人の場所。</summary>
    public Vector3 Eye{
        get{
            Matrix4x4.Invert(this.View,out var Back);
            return Back.Translation;
        }
    }

    private Vector3 Project(Vector3 Value){
        var Seen=Vector3.Transform(Value,this.View);
        if(Seen.Z<0.01f){return new(0f,0f,-1f);}
        return new(this.Width*0.5f+Seen.X*this.Focal/Seen.Z,this.Height*0.5f-Seen.Y*this.Focal/Seen.Z,Seen.Z);
    }

    /// <param name="Colors">頂点ごとのリニアの色。null なら <paramref name="Color"/> を使う。</param>
    public void Draw(Vector3[] Places,Vector3[] Normals,int[] Corners,Vector3 Color,Vector3[]? Colors=null){
        if(this.Screen.Length<Places.Length){
            this.Screen=new Vector3[Places.Length];
            this.Light=new float[Places.Length];
        }
        var Lamp=Vector3.Normalize(new Vector3(-0.45f,0.7f,-0.75f));
        for(var Index=0;Index<Places.Length;Index++){
            this.Screen[Index]=this.Project(Places[Index]);
            var Normal=Vector3.TransformNormal(Normals[Index],this.View);
            // 裏側から見える面は、裏返して明るさを決める。
            if(Vector3.Dot(Normal,Vector3.Transform(Places[Index],this.View))>0f){Normal=-Normal;}
            this.Light[Index]=0.28f+0.95f*Math.Max(0f,Vector3.Dot(Normal,Lamp))+0.12f*Math.Max(0f,Normal.Y);
        }
        // 絵を横の帯に分け、同時に塗る。帯の中は元の順に塗るので、できる絵は 1 本ずつ塗ったときと同じ。
        var Bands=Math.Clamp(Environment.ProcessorCount,1,Math.Min(16,this.Height));
        Parallel.For(0,Bands,Band=>{
            var (First,Last)=(this.Height*Band/Bands,this.Height*(Band+1)/Bands-1);
            for(var Corner=0;Corner+2<Corners.Length;Corner+=3){
                var (A,B,C)=(Corners[Corner],Corners[Corner+1],Corners[Corner+2]);
                var Tone=Color;
                if(Colors!=null){Tone*=(Colors[A]+Colors[B]+Colors[C])/3f;}
                this.Fill(First,Last,this.Screen[A],this.Screen[B],this.Screen[C],this.Light[A],this.Light[B],this.Light[C],Tone);
            }
        });
    }

    private void Fill(int First,int Last,Vector3 A,Vector3 B,Vector3 C,float LightA,float LightB,float LightC,Vector3 Color){
        if(A.Z<=0f||B.Z<=0f||C.Z<=0f){return;}
        if(Math.Max(A.Y,Math.Max(B.Y,C.Y))<First||Math.Min(A.Y,Math.Min(B.Y,C.Y))>Last+1){return;}
        var Area=(B.X-A.X)*(C.Y-A.Y)-(B.Y-A.Y)*(C.X-A.X);
        if(MathF.Abs(Area)<1e-6f){return;}
        var Left=Math.Max(0,(int)MathF.Floor(Math.Min(A.X,Math.Min(B.X,C.X))));
        var Right=Math.Min(this.Width-1,(int)MathF.Ceiling(Math.Max(A.X,Math.Max(B.X,C.X))));
        var Top=Math.Max(First,(int)MathF.Floor(Math.Min(A.Y,Math.Min(B.Y,C.Y))));
        var Bottom=Math.Min(Last,(int)MathF.Ceiling(Math.Max(A.Y,Math.Max(B.Y,C.Y))));
        var Scale=1f/Area;
        var (StepB,StepC)=((C.Y-A.Y)*Scale,-(B.Y-A.Y)*Scale);
        for(var Row=Top;Row<=Bottom;Row++){
            var Y=Row+0.5f-A.Y;
            var X=Left+0.5f-A.X;
            var ShareB=(X*(C.Y-A.Y)-Y*(C.X-A.X))*Scale;
            var ShareC=(Y*(B.X-A.X)-X*(B.Y-A.Y))*Scale;
            var At=Row*this.Width+Left;
            for(var Column=Left;Column<=Right;Column++,At++,ShareB+=StepB,ShareC+=StepC){
                var ShareA=1f-ShareB-ShareC;
                if(ShareA<0f||ShareB<0f||ShareC<0f){continue;}
                var Z=A.Z*ShareA+B.Z*ShareB+C.Z*ShareC;
                if(Z>=this.Depth[At]){continue;}
                this.Depth[At]=Z;
                this.Write(At,Color*(LightA*ShareA+LightB*ShareB+LightC*ShareC));
            }
        }
    }

    private void Write(int At,Vector3 Color){
        At*=4;
        this.Pixels[At]=Shown(Color.Z);
        this.Pixels[At+1]=Shown(Color.Y);
        this.Pixels[At+2]=Shown(Color.X);
    }

    /// <param name="Front">形の手前に描く。骨を見せるときに使う。</param>
    public void Line(Vector3 From,Vector3 To,Vector3 Color,float Thickness,bool Front){
        var (A,B)=(this.Project(From),this.Project(To));
        if(A.Z<=0f||B.Z<=0f){return;}
        var Length=MathF.Max(MathF.Abs(B.X-A.X),MathF.Abs(B.Y-A.Y));
        var Steps=Math.Clamp((int)MathF.Ceiling(Length),1,8192);
        var Half=Thickness/2f;
        for(var Step=0;Step<=Steps;Step++){
            var Place=Vector3.Lerp(A,B,Step/(float)Steps);
            for(var Row=(int)MathF.Round(Place.Y-Half);Row<MathF.Round(Place.Y+Half+0.01f);Row++){
                for(var Column=(int)MathF.Round(Place.X-Half);Column<MathF.Round(Place.X+Half+0.01f);Column++){
                    if((uint)Row>=(uint)this.Height||(uint)Column>=(uint)this.Width){continue;}
                    var At=Row*this.Width+Column;
                    if(!Front&&Place.Z>=this.Depth[At]){continue;}
                    if(!Front){this.Depth[At]=Place.Z;}
                    this.Write(At,Color);
                }
            }
        }
    }

    /// <summary>50 cm ごとの床の目。進んだ分だけ後ろへ流す。</summary>
    public void Floor(float Travelled){
        const float Space=0.5f,Reach=2f;
        var Shift=Travelled%Space;
        for(var Way=-Reach;Way<=Reach+0.01f;Way+=Space){
            this.Line(new(Way,0f,-Reach),new(Way,0f,Reach),new(0.06f,0.055f,0.1f),1f,Front:false);
            this.Line(new(-Reach,0f,Way-Shift),new(Reach,0f,Way-Shift),new(0.06f,0.055f,0.1f),1f,Front:false);
        }
    }
}
