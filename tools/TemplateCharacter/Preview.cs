using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
namespace AIGameEngine.TemplateCharacter;

/// <summary>ゲームに入れる前に形を見るための、簡単な絵。左から正面・斜め・横・背面、下段は顔と手の拡大。</summary>
internal static class Preview{
    private const int Width=1800;
    private const int Height=1500;

    public static void Write(string Path,IReadOnlyList<(Paint Paint,Mesh Mesh)> Groups,Vector3 Head,Vector3 Hand){
        var Color=new Vector3[Width*Height];
        Array.Fill(Color,new(0.32f,0.34f,0.37f));
        var Middle=new Vector3(0,0.98f,0);
        Draw(0,0,450,900,0,0,Middle,430);
        Draw(450,0,450,900,0.6f,0.15f,Middle,430);
        Draw(900,0,450,900,MathF.PI/2,0,Middle,430);
        Draw(1350,0,450,900,MathF.PI,0,Middle,430);
        Draw(0,900,600,600,0.35f,0,Head,1250);
        Draw(600,900,600,600,-0.9f,0.9f,Middle,420);
        Draw(1200,900,600,600,0.9f,0.1f,Hand,2400);
        Save(Path,Color);

        void Draw(int Left,int Top,int Wide,int Tall,float Yaw,float Pitch,Vector3 Target,float Scale){
            var Turn=Matrix4x4.CreateRotationY(-Yaw)*Matrix4x4.CreateRotationX(Pitch);
            var Depth=new float[Wide*Tall];
            Array.Fill(Depth,float.MinValue);
            var Light=Vector3.Normalize(new(-0.45f,0.75f,0.6f));
            foreach(var (Paint,Mesh) in Groups){
                var Points=Mesh.Vertices.ConvertAll(V=>Vector3.Transform(V.Position-Target,Turn));
                var Normals=Mesh.Vertices.ConvertAll(V=>Vector3.TransformNormal(V.Normal,Turn));
                for(var Index=0;Index<Mesh.Indices.Count;Index+=3){
                    int I=Mesh.Indices[Index],J=Mesh.Indices[Index+1],K=Mesh.Indices[Index+2];
                    Vector2 A=Screen(Points[I]),B=Screen(Points[J]),C=Screen(Points[K]);
                    var Area=(B.X-A.X)*(C.Y-A.Y)-(B.Y-A.Y)*(C.X-A.X);
                    // 裏向きの面を描かないので、面の向きの間違いが穴として見える。
                    if(Area>=0){
                        continue;
                    }
                    var X0=Math.Max((int)MathF.Min(A.X,MathF.Min(B.X,C.X)),0);
                    var X1=Math.Min((int)MathF.Max(A.X,MathF.Max(B.X,C.X))+1,Wide-1);
                    var Y0=Math.Max((int)MathF.Min(A.Y,MathF.Min(B.Y,C.Y)),0);
                    var Y1=Math.Min((int)MathF.Max(A.Y,MathF.Max(B.Y,C.Y))+1,Tall-1);
                    for(var Y=Y0;Y<=Y1;Y++){
                        for(var X=X0;X<=X1;X++){
                            var P=new Vector2(X,Y);
                            var U=((C.X-B.X)*(P.Y-B.Y)-(C.Y-B.Y)*(P.X-B.X))/Area;
                            var V=((A.X-C.X)*(P.Y-C.Y)-(A.Y-C.Y)*(P.X-C.X))/Area;
                            var W=1-U-V;
                            if(U<-0.001f||V<-0.001f||W<-0.001f){
                                continue;
                            }
                            var Z=Points[I].Z*U+Points[J].Z*V+Points[K].Z*W;
                            if(Z<=Depth[X+Y*Wide]){
                                continue;
                            }
                            Depth[X+Y*Wide]=Z;
                            var N=Vector3.Normalize(Normals[I]*U+Normals[J]*V+Normals[K]*W);
                            var Shine=MathF.Pow(MathF.Max(Vector3.Dot(N,Vector3.Normalize(Light+Vector3.UnitZ)),0),40)*(1-Paint.Roughness)*0.5f;
                            var Lit=MathF.Max(Vector3.Dot(N,Light),0)*0.95f+0.22f+N.Y*0.1f;
                            Color[Left+X+(Top+Y)*Width]=Paint.Color*Lit+new Vector3(Shine)+Paint.Glow;
                        }
                    }
                }
            }

            Vector2 Screen(Vector3 Point)=>new(Wide/2f+Point.X*Scale,Tall/2f-Point.Y*Scale);
        }
    }

    private static void Save(string Path,Vector3[] Color){
        var Rows=new byte[Height*(Width*3+1)];
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Value=Vector3.Clamp(Color[X+Y*Width],Vector3.Zero,Vector3.One);
                var At=Y*(Width*3+1)+1+X*3;
                Rows[At]=(byte)(MathF.Pow(Value.X,1/2.2f)*255);
                Rows[At+1]=(byte)(MathF.Pow(Value.Y,1/2.2f)*255);
                Rows[At+2]=(byte)(MathF.Pow(Value.Z,1/2.2f)*255);
            }
        }
        using var Packed=new MemoryStream();
        using(var Zip=new ZLibStream(Packed,CompressionLevel.Optimal,true)){
            Zip.Write(Rows);
        }
        var Header=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(Header,Width);
        BinaryPrimitives.WriteInt32BigEndian(Header.AsSpan(4),Height);
        Header[8]=8;
        Header[9]=2;
        using var Output=File.Create(Path);
        Output.Write([137,80,78,71,13,10,26,10]);
        Chunk("IHDR",Header);
        Chunk("IDAT",Packed.ToArray());
        Chunk("IEND",[]);

        void Chunk(string Name,byte[] Data){
            byte[] Body=[..System.Text.Encoding.ASCII.GetBytes(Name),..Data];
            var Number=new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(Number,Data.Length);
            Output.Write(Number);
            Output.Write(Body);
            var Check=uint.MaxValue;
            foreach(var Byte in Body){
                Check^=Byte;
                for(var Bit=0;Bit<8;Bit++){
                    Check=(Check&1)!=0?Check>>1^0xEDB88320:Check>>1;
                }
            }
            BinaryPrimitives.WriteUInt32BigEndian(Number,~Check);
            Output.Write(Number);
        }
    }
}
