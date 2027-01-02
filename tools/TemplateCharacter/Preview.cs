using System.Numerics;
namespace AIGameEngine.TemplateCharacter;

/// <summary>ゲームに入れる前に形を見るための、簡単な絵。左から正面・斜め・横・背面、下段は顔と手の拡大。</summary>
internal sealed class Preview{
    private const int Width=1800;
    private const int Height=1500;
    private static readonly Vector3 Background=new(0.32f,0.34f,0.37f);
    private static readonly Vector3 Light=Vector3.Normalize(new(-0.45f,0.75f,0.6f));
    private static readonly Vector3 Halfway=Vector3.Normalize(Light+Vector3.UnitZ);
    private readonly Vector3[] color=new Vector3[Width*Height];

    private Preview(){
        Array.Fill(this.color,Background);
    }

    public static void Write(string Path,IReadOnlyList<(Paint Paint,Mesh Mesh)> Groups,Vector3 Head,Vector3 Hand){
        var Middle=new Vector3(0,0.98f,0);
        View[] Views=[
            new(0,0,450,900,0,0,Middle,430),
            new(450,0,450,900,0.6f,0.15f,Middle,430),
            new(900,0,450,900,MathF.PI/2,0,Middle,430),
            new(1350,0,450,900,MathF.PI,0,Middle,430),
            new(0,900,600,600,0.35f,0,Head,1250),
            new(600,900,600,600,-0.9f,0.9f,Middle,420),
            new(1200,900,600,600,0.9f,0.1f,Hand,2400),
        ];
        var Picture=new Preview();
        foreach(var View in Views){
            Picture.Draw(View,Groups);
        }
        Png.Write(Path,Picture.color,Width,Height);
    }

    private void Draw(View View,IReadOnlyList<(Paint Paint,Mesh Mesh)> Groups){
        var Turn=Matrix4x4.CreateRotationY(-View.Yaw)*Matrix4x4.CreateRotationX(View.Pitch);
        var Depth=new float[View.Width*View.Height];
        Array.Fill(Depth,float.MinValue);
        foreach(var (Paint,Mesh) in Groups){
            var Corners=Mesh.Vertices.ConvertAll(Vertex=>new Corner(Vector3.Transform(Vertex.Position-View.Target,Turn),Vector3.TransformNormal(Vertex.Normal,Turn)));
            for(var Index=0;Index<Mesh.Indices.Count;Index+=3){
                this.Fill(View,Depth,Paint,Corners[Mesh.Indices[Index]],Corners[Mesh.Indices[Index+1]],Corners[Mesh.Indices[Index+2]]);
            }
        }
    }

    private void Fill(View View,float[] Depth,Paint Paint,Corner I,Corner J,Corner K){
        Vector2 A=View.Screen(I.Position),B=View.Screen(J.Position),C=View.Screen(K.Position);
        var Area=(B.X-A.X)*(C.Y-A.Y)-(B.Y-A.Y)*(C.X-A.X);
        // 裏向きの面を描かないので、面の向きの間違いが穴として見える。
        if(Area>=0){
            return;
        }
        var Low=Vector2.Min(A,Vector2.Min(B,C));
        var High=Vector2.Max(A,Vector2.Max(B,C));
        int X0=Math.Max((int)Low.X,0),X1=Math.Min((int)High.X+1,View.Width-1);
        int Y0=Math.Max((int)Low.Y,0),Y1=Math.Min((int)High.Y+1,View.Height-1);
        for(var Y=Y0;Y<=Y1;Y++){
            for(var X=X0;X<=X1;X++){
                var U=((C.X-B.X)*(Y-B.Y)-(C.Y-B.Y)*(X-B.X))/Area;
                var V=((A.X-C.X)*(Y-C.Y)-(A.Y-C.Y)*(X-C.X))/Area;
                var W=1-U-V;
                if(U<-0.001f||V<-0.001f||W<-0.001f){
                    continue;
                }
                var Z=I.Position.Z*U+J.Position.Z*V+K.Position.Z*W;
                if(Z<=Depth[X+Y*View.Width]){
                    continue;
                }
                Depth[X+Y*View.Width]=Z;
                this.color[View.Left+X+(View.Top+Y)*Width]=Shade(Paint,Vector3.Normalize(I.Normal*U+J.Normal*V+K.Normal*W));
            }
        }
    }

    private static Vector3 Shade(Paint Paint,Vector3 Normal){
        var Shine=MathF.Pow(MathF.Max(Vector3.Dot(Normal,Halfway),0),40)*(1-Paint.Roughness)*0.5f;
        var Lit=MathF.Max(Vector3.Dot(Normal,Light),0)*0.95f+0.22f+Normal.Y*0.1f;
        return Paint.Color*Lit+new Vector3(Shine)+Paint.Glow;
    }

    private readonly record struct Corner(Vector3 Position,Vector3 Normal);

    /// <summary>絵の中の1こま。置く場所と大きさ、見る向き、中心に写す点、1メートルあたりの画素の数。</summary>
    private sealed record View(int Left,int Top,int Width,int Height,float Yaw,float Pitch,Vector3 Target,float Scale){
        public Vector2 Screen(Vector3 Point)=>new(this.Width/2f+Point.X*this.Scale,this.Height/2f-Point.Y*this.Scale);
    }
}
