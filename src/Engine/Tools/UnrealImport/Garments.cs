using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Rendering;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// UE の体に付いた布（tools/UnrealExport の ClothExport が書いた .cloth.json）を、エンジンの布（.cgecloth）へ直す。
/// UE では体の形の一部の区分が布になるので、その区分を体の形から抜き、体の子に置く布の素材にする。
/// </summary>
internal static class Garments{
    internal const string Extension=".cloth.json";
    /// <summary>描かない印の付いた部分の形を書いたファイル。</summary>
    internal const string HiddenExtension=".hidden.json";
    /// <summary>布になる区分 1 つ。</summary>
    /// <param name="Slot">UE の材質の番号。</param>
    internal readonly record struct Sheet(string Asset,int Slot);
    private static readonly Dictionary<string,Sheet[]> Known=new(StringComparer.Ordinal);
    /// <summary>重みの並びの、UE での番号（EChaosWeightMapTarget）。</summary>
    private enum Map{MaxDistance=1,BackstopDistance=2,BackstopRadius=3,AnimDrive=4}
    internal static IReadOnlyList<Sheet> Import(Source Source,string Package){
        if(Known.TryGetValue(Package,out var Found)){return Found;}
        var Result=new List<Sheet>();
        if(File.Exists(Source.File(Package,Extension))){
            using var Document=JsonDocument.Parse(File.ReadAllBytes(Source.File(Package,Extension)));
            foreach(var Garment in Document.RootElement.EnumerateArray()){
                if(Garment.GetProperty("Convex").GetInt32()>0){Source.Miss(T("布が当たる、角ばった形（凸包）","Angular collision shapes for cloth (convex hulls)","Formas angulosas de colisión para la tela (envolventes convexas)","与布料碰撞的棱角形状（凸包）","천이 부딪히는 각진 형태(볼록 껍질)"));}
                foreach(var Section in Garment.GetProperty("Sections").EnumerateArray()){
                    var Asset=UnrealImport.Source.Asset(Package,".布"+Result.Count+".cgecloth");
                    UnrealImport.Source.WriteBytes(Source.AssetFile(Asset),Convert(Garment,Section).ToBytes());
                    Result.Add(new(Asset,Section.GetProperty("Material").GetInt32()));
                }
            }
        }
        return Known[Package]=[.. Result];
    }
    private static float[] Numbers(JsonElement Value)=>[.. Value.EnumerateArray().Select(static Item=>Item.GetSingle())];
    private static int[] Whole(JsonElement Value)=>[.. Value.EnumerateArray().Select(static Item=>Item.GetInt32())];
    /// <summary>UE の軸の向きを、エンジンの軸の向きへ。</summary>
    private static Vector3 Axis(ReadOnlySpan<float> Value)=>new(Value[0],Value[2],-Value[1]);
    private static Vector3[] Vectors(JsonElement Value,int Step,float Scale){
        var All=Numbers(Value);
        var Result=new Vector3[All.Length/Step];
        for(var Index=0;Index<Result.Length;Index++){Result[Index]=Axis(All.AsSpan(Index*Step,3))*Scale;}
        return Result;
    }
    internal static ClothGarment Convert(JsonElement Garment,JsonElement Section){
        var Joints=Garment.GetProperty("Bones").EnumerateArray().Select(static Item=>Item.GetString()!).ToList();
        int Joint(string Name){
            var Index=Joints.IndexOf(Name);
            if(Index>=0){return Index;}
            Joints.Add(Name);
            return Joints.Count-1;
        }
        var Values=new Values(Garment.GetProperty("Settings"));
        var Places=Vectors(Garment.GetProperty("Positions"),3,0.01f);
        var Normals=Vectors(Garment.GetProperty("Normals"),3,1f);
        var Triangles=Whole(Garment.GetProperty("Triangles"));
        var Points=Points_(Garment,Values,Places,Normals,Triangles);
        var Reference=0;
        if(Garment.TryGetProperty("ReferenceBone",out var Base)){Reference=Joint(Base.GetString()!);}
        var Colliders=Garment.GetProperty("Shapes").EnumerateArray().Select(Shape=>Collider(Shape,Joint(Shape.GetProperty("Bone").GetString()!))).ToArray();
        var Bare=new ClothGarment{Joints=[.. Joints],Reference=Reference,Settings=Settings(Values),Points=Points,Triangles=Triangles,Vertices=[],Indices=[],Colliders=Colliders};
        var Smooth=new Vector3[Places.Length];
        ClothGarment.Smooth(Places,Triangles,ClothGarment.FacingOf(Bare),Smooth);
        var Shown=Vectors(Section.GetProperty("Positions"),3,0.01f);
        var ShownNormals=Vectors(Section.GetProperty("Normals"),3,1f);
        var Tangents=Numbers(Section.GetProperty("Tangents"));
        var Uvs=Numbers(Section.GetProperty("Uvs"));
        var Vertices=new GarmentVertex[Shown.Length];
        for(var Index=0;Index<Vertices.Length;Index++){
            var Place=Shown[Index];
            var Triangle=Nearest(Place,Places,Triangles);
            var (A,B,C)=(Triangles[Triangle*3],Triangles[Triangle*3+1],Triangles[Triangle*3+2]);
            Vector3 On(Vector3 Point)=>ClothGarment.On(Point,Places[A],Places[B],Places[C],Smooth[A],Smooth[B],Smooth[C]);
            // 従法線の向きは、形の読み込み（glTF から左手の軸へ）と同じく、符号が逆になる。
            var Side=1f;
            if(Tangents[Index*4+3]>=0f){Side=-1f;}
            Vertices[Index]=new(Triangle,On(Place),On(Place+ShownNormals[Index]*0.01f),On(Place+Axis(Tangents.AsSpan(Index*4,3))*0.01f),Side,new(Uvs[Index*2],Uvs[Index*2+1]));
        }
        var Result=new ClothGarment{Joints=Bare.Joints,Reference=Reference,Settings=Bare.Settings,Points=Points,Triangles=Triangles,Vertices=Vertices,Indices=Facing(Whole(Section.GetProperty("Indices")),Shown,ShownNormals),Colliders=Colliders};
        if(Result.Problem() is {} Problem){throw new InvalidDataException(T("布に直せません（","Cannot convert to cloth (","No se puede convertir en tela (","无法转换为布料（","천으로 변환할 수 없습니다(")+Garment.GetProperty("Name").GetString()+T("）：","): ","): ","）：","): ")+Problem);}
        return Result;
    }
    private static GarmentPoint[] Points_(JsonElement Garment,Values Values,Vector3[] Places,Vector3[] Normals,int[] Triangles){
        var Masses=Masses_(Values,Places,Triangles);
        var Fixed=Whole(Garment.GetProperty("Fixed"));
        var Maps=Garment.GetProperty("Maps");
        float[]? Weights(Map Which){
            if(Maps.TryGetProperty(((int)Which).ToString(System.Globalization.CultureInfo.InvariantCulture),out var Found)&&Found.GetArrayLength()==Places.Length){return Numbers(Found);}
            return null;
        }
        var (Reach,Back,Radius,Drive)=(Weights(Map.MaxDistance),Weights(Map.BackstopDistance),Weights(Map.BackstopRadius),Weights(Map.AnimDrive));
        var (Low,High)=Values.Range("AnimDriveStiffness",0);
        var Which=Garment.GetProperty("Joints").EnumerateArray().Select(Whole).ToArray();
        var HowMuch=Garment.GetProperty("Weights").EnumerateArray().Select(Numbers).ToArray();
        var Result=new GarmentPoint[Places.Length];
        for(var Index=0;Index<Result.Length;Index++){
            // UE は、離れてよい距離が 0.1 cm より短い点を留める。
            var Held=Index<Fixed.Length&&Fixed[Index]!=0;
            var Far=1000f;
            if(Reach is not null){(Held,Far)=(Reach[Index]<0.1f,Reach[Index]*0.01f);}
            var Mass=Masses[Index];
            if(Held){Mass=0f;}
            var (Depth,Ball)=(0f,0f);
            if(Back is not null&&Radius is not null){
                (Depth,Ball)=(Back[Index]*0.01f,Radius[Index]*0.01f);
                // 古い決まりでは、距離に球の半径も入っている。
                if(Values.Flag("bUseLegacyBackstop")){Depth-=Ball;}
            }
            var Pull=Low;
            if(Drive is not null){Pull=Low+(High-Low)*Drive[Index];}
            var Strong=Which[Index].Zip(HowMuch[Index]).Where(static Pair=>Pair.Second>0f).OrderByDescending(static Pair=>Pair.Second).Take(4).ToArray();
            var Sum=Strong.Sum(static Pair=>Pair.Second);
            (int Joint,float Weight) At(int Place){
                if(Place>=Strong.Length){return (0,0f);}
                return (Strong[Place].First,Strong[Place].Second/Sum);
            }
            var (A,B,C,D)=(At(0),At(1),At(2),At(3));
            Result[Index]=new(Places[Index],Normals[Index],(A.Joint,B.Joint,C.Joint,D.Joint),new(A.Weight,B.Weight,C.Weight,D.Weight),Mass,Far,Depth,Ball,Math.Clamp(Pull,0f,1f));
        }
        return Result;
    }
    /// <summary>点ごとの重さ（kg）。</summary>
    private static float[] Masses_(Values Values,Vector3[] Places,int[] Triangles){
        var Result=new float[Places.Length];
        var Whole=0f;
        for(var Corner=0;Corner<Triangles.Length;Corner+=3){
            var Area=Vector3.Cross(Places[Triangles[Corner+1]]-Places[Triangles[Corner]],Places[Triangles[Corner+2]]-Places[Triangles[Corner]]).Length()*0.5f;
            Whole+=Area;
            for(var Turn=0;Turn<3;Turn++){Result[Triangles[Corner+Turn]]+=Area/3f;}
        }
        var Mode=Values.Text("MassMode");
        var Scale=Values.Number("Density",0.35f);
        if(Mode=="TotalMass"&&Whole>0f){Scale=Values.Number("TotalMass",0.5f)/Whole;}
        var Least=MathF.Max(Values.Number("MinPerParticleMass",0.0001f),1e-6f);
        foreach(ref var Mass in Result.AsSpan()){
            if(Mode=="UniformMass"){Mass=Values.Number("UniformMass",0.00015f);}else{Mass*=Scale;}
            Mass=MathF.Max(Mass,Least);
        }
        return Result;
    }
    private static GarmentSettings Settings(Values Values){
        var Result=new GarmentSettings{
            Edge=Values.Range("EdgeStiffnessWeighted",1).Low,Bend=Values.Range("BendingStiffnessWeighted",1).Low,Area=Values.Range("AreaStiffnessWeighted",1).Low,TetherScale=Values.Range("TetherScale",1).Low,
            Damping=Values.Number("DampingCoefficient",0.01f),LocalDamping=Math.Clamp(Values.Number("LocalDampingCoefficient",0f),0f,1f),Drag=Values.Range("Drag",0.035f).Low,Lift=Values.Range("Lift",0.035f).Low,PullScale=Values.Number("GravityScale",1),
            Thickness=Values.Number("CollisionThickness",1)*0.01f,Friction=Math.Clamp(Values.Number("FrictionCoefficient",0.8f),0f,1f),
            LinearLag=Math.Clamp(Values.Vector("LinearVelocityScale",0.75f),0f,1f),AngularLag=Math.Clamp(Values.Number("AngularVelocityScale",0.75f),0f,1f),
            Iterations=Math.Clamp((int)Values.Number("IterationCount",1),1,16)*Math.Clamp((int)Values.Number("SubdivisionCount",1),1,8),
        };
        if(Values.Range("TetherStiffness",1).Low<=0f){Result.TetherScale=0f;}
        if(Values.Flag("bUseSelfCollisions")){Result.SelfThickness=Values.Number("SelfCollisionThickness",2)*0.01f;}
        if(Values.Flag("bUseGravityOverride")){Result.PullScale=Values.Number("Gravity.Z",-980.665f)/-980.665f;}
        return Result;
    }
    private static GarmentCollider Collider(JsonElement Shape,int Joint){
        var Centre=Axis(Numbers(Shape.GetProperty("Place")))*0.01f;
        var Parts=Numbers(Shape.GetProperty("Turn"));
        var Turn=Quaternion.Normalize(new(Parts[0],Parts[2],-Parts[1],Parts[3]));
        if(Shape.GetProperty("Kind").GetString()=="Box"){
            var Half=Numbers(Shape.GetProperty("Half"));
            return new(Joint,Centre,Centre,0f,0f,new Vector3(Half[0],Half[2],Half[1])*0.01f,Turn);
        }
        // UE の丸い棒は、部品の Z（エンジンの上）に沿う。
        var Along=Vector3.Transform(Vector3.UnitY,Turn)*(Shape.GetProperty("Length").GetSingle()*0.005f);
        return new(Joint,Centre+Along,Centre-Along,Shape.GetProperty("Top").GetSingle()*0.01f,Shape.GetProperty("Bottom").GetSingle()*0.01f,Vector3.Zero,Quaternion.Identity);
    }
    /// <summary>三角形の並びを、エンジンの表の向きにそろえる。</summary>
    private static uint[] Facing(int[] Indices,Vector3[] Places,Vector3[] Normals){
        var Same=0f;
        for(var Corner=0;Corner<Indices.Length;Corner+=3){
            var (A,B,C)=(Indices[Corner],Indices[Corner+1],Indices[Corner+2]);
            Same+=Vector3.Dot(Vector3.Cross(Places[B]-Places[A],Places[C]-Places[A]),Normals[A]+Normals[B]+Normals[C]);
        }
        var Result=Array.ConvertAll(Indices,static Index=>(uint)Index);
        if(Same>=0f){return Result;}
        for(var Corner=0;Corner<Result.Length;Corner+=3){(Result[Corner+1],Result[Corner+2])=(Result[Corner+2],Result[Corner+1]);}
        return Result;
    }
    private static int Nearest(Vector3 Point,Vector3[] Places,int[] Triangles){
        var (Best,Least)=(0,float.MaxValue);
        for(var Corner=0;Corner<Triangles.Length;Corner+=3){
            var Away=Vector3.DistanceSquared(Point,Closest(Point,Places[Triangles[Corner]],Places[Triangles[Corner+1]],Places[Triangles[Corner+2]]));
            if(Away<Least){(Best,Least)=(Corner/3,Away);}
        }
        return Best;
    }
    /// <summary>三角形の中で、点にいちばん近い場所。</summary>
    internal static Vector3 Closest(Vector3 Point,Vector3 A,Vector3 B,Vector3 C){
        var Face=Vector3.Cross(B-A,C-A);
        var Area=Face.LengthSquared();
        if(Area>1e-20f){
            var Foot=Point-Face*(Vector3.Dot(Point-A,Face)/Area);
            var (First,Second)=(Vector3.Dot(Vector3.Cross(C-B,Foot-B),Face),Vector3.Dot(Vector3.Cross(A-C,Foot-C),Face));
            if(First>=0f&&Second>=0f&&First+Second<=Area){return Foot;}
        }
        static Vector3 OnEdge(Vector3 Point,Vector3 From,Vector3 To){
            var Along=To-From;
            return From+Along*Math.Clamp(Vector3.Dot(Point-From,Along)/MathF.Max(Along.LengthSquared(),1e-20f),0f,1f);
        }
        return new[]{OnEdge(Point,A,B),OnEdge(Point,B,C),OnEdge(Point,C,A)}.MinBy(Near=>Vector3.DistanceSquared(Near,Point));
    }
    /// <summary>体の形（glb）から、布になる三角形や、描かない三角形を抜く。何も残らない部分には、見えないほど小さな三角形を 1 枚残し、材質の順番を変えない。</summary>
    /// <param name="Cloth"><c>.cloth.json</c> か <c>.hidden.json</c> の中身。</param>
    internal static byte[] Strip(byte[] Bytes,byte[] Cloth){
        using var Document=JsonDocument.Parse(Cloth);
        var Gone=new HashSet<(Key,Key,Key)>();
        foreach(var Section in Document.RootElement.EnumerateArray().SelectMany(static Garment=>Garment.GetProperty("Sections").EnumerateArray())){
            var Places=Vectors(Section.GetProperty("Positions"),3,0.01f);
            var Indices=Whole(Section.GetProperty("Indices"));
            for(var Corner=0;Corner<Indices.Length;Corner+=3){Gone.Add(Sorted(Key.Of(Places[Indices[Corner]]),Key.Of(Places[Indices[Corner+1]]),Key.Of(Places[Indices[Corner+2]])));}
        }
        var JsonLength=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12));
        var Root=JsonNode.Parse(Bytes.AsSpan(20,JsonLength))!.AsObject();
        var Data=Bytes.AsSpan(20+JsonLength+8).ToArray();
        var Removed=0;
        foreach(var Primitive in Root["meshes"]!.AsArray().SelectMany(static Mesh=>Mesh!["primitives"]!.AsArray())){
            var Attributes=Primitive!["attributes"]!.AsObject();
            var Position=new Row(Root,(int)Attributes["POSITION"]!);
            var Index=new Row(Root,(int)Primitive["indices"]!);
            var Kept=0;
            uint At(int Corner){
                var Value=0u;
                for(var Byte=0;Byte<Index.Size;Byte++){Value|=(uint)Data[Index.Start+Corner*Index.Step+Byte]<<Byte*8;}
                return Value;
            }
            void Put(int Corner,uint Value){
                for(var Byte=0;Byte<Index.Size;Byte++){Data[Index.Start+Corner*Index.Step+Byte]=(byte)(Value>>Byte*8);}
            }
            Key Of(uint Vertex){
                float Part(int Offset)=>BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(Position.Start+(int)Vertex*Position.Step+Offset));
                // glTF の前後（Z）は、エンジンと逆。
                return Key.Of(new(Part(0),Part(4),-Part(8)));
            }
            for(var Corner=0;Corner<Index.Count;Corner+=3){
                var (A,B,C)=(At(Corner),At(Corner+1),At(Corner+2));
                if(Gone.Contains(Sorted(Of(A),Of(B),Of(C)))){
                    Removed++;
                    continue;
                }
                Put(Kept,A);
                Put(Kept+1,B);
                Put(Kept+2,C);
                Kept+=3;
            }
            if(Kept==0){
                foreach(var (_,Accessor) in Attributes){
                    var Row=new Row(Root,(int)Accessor!);
                    for(var Vertex=1;Vertex<3;Vertex++){Data.AsSpan(Row.Start,Row.Size).CopyTo(Data.AsSpan(Row.Start+Vertex*Row.Step));}
                }
                for(var Vertex=1;Vertex<3;Vertex++){
                    var Place=Data.AsSpan(Position.Start+Vertex*Position.Step+(Vertex-1)*4);
                    BinaryPrimitives.WriteSingleLittleEndian(Place,BinaryPrimitives.ReadSingleLittleEndian(Place)+0.0001f);
                }
                for(var Corner=0;Corner<3;Corner++){Put(Corner,(uint)Corner);}
                Kept=3;
            }
            Root["accessors"]![(int)Primitive["indices"]!]!["count"]=Kept;
        }
        // 見つからない三角形があると、布と体の形が二重に描かれる。
        if(Removed<Gone.Count){throw new InvalidDataException(T($"体の形から抜けなかった三角形が {Gone.Count-Removed} 枚あります",$"{Gone.Count-Removed} triangles could not be removed from the body mesh",$"No se pudieron quitar {Gone.Count-Removed} triángulos de la malla del cuerpo",$"有 {Gone.Count-Removed} 个三角形无法从身体网格中去除",$"몸 메시에서 제거하지 못한 삼각형이 {Gone.Count-Removed}개 있습니다"));}
        return Pack(Bytes,Root,Data);
    }
    private static byte[] Pack(byte[] Bytes,JsonObject Root,byte[] Data){
        var Text=Encoding.UTF8.GetBytes(Root.ToJsonString());
        var Length=(Text.Length+3)&~3;
        var Result=new byte[28+Length+Data.Length];
        Bytes.AsSpan(0,20).CopyTo(Result);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(8),Result.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(12),Length);
        Result.AsSpan(20,Length).Fill((byte)' ');
        Text.CopyTo(Result,20);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(20+Length),Data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(Result.AsSpan(24+Length),0x004E4942);
        Data.CopyTo(Result.AsSpan(28+Length));
        return Result;
    }
    private static (Key,Key,Key) Sorted(Key A,Key B,Key C){
        if(B.CompareTo(A)<0){(A,B)=(B,A);}
        if(C.CompareTo(B)<0){(B,C)=(C,B);}
        if(B.CompareTo(A)<0){(A,B)=(B,A);}
        return (A,B,C);
    }
    /// <summary>同じ頂点を見分けるための、0.02 mm の目に丸めた場所。</summary>
    private readonly record struct Key(int X,int Y,int Z):IComparable<Key>{
        internal static Key Of(Vector3 Place)=>new((int)MathF.Round(Place.X*50000f),(int)MathF.Round(Place.Y*50000f),(int)MathF.Round(Place.Z*50000f));
        public int CompareTo(Key Other)=>(this.X,this.Y,this.Z).CompareTo((Other.X,Other.Y,Other.Z));
    }
    /// <summary>glb の中の並び 1 つの、始まり・間隔・1 個の大きさ・数。</summary>
    private readonly record struct Row(int Start,int Step,int Size,int Count){
        internal Row(JsonObject Root,int Accessor):this(0,0,0,0){
            var Info=Root["accessors"]![Accessor]!;
            var View=Root["bufferViews"]![(int)Info["bufferView"]!]!;
            var Each=(int)Info["componentType"]! switch{5120 or 5121=>1,5122 or 5123=>2,_=>4};
            var Parts=(string)Info["type"]! switch{"SCALAR"=>1,"VEC2"=>2,"VEC3"=>3,_=>4};
            this.Size=Each*Parts;
            this.Step=(int?)View["byteStride"]??this.Size;
            this.Start=((int?)View["byteOffset"]??0)+((int?)Info["byteOffset"]??0);
            this.Count=(int)Info["count"]!;
        }
    }
    /// <summary>布の設定の値を、名前で引く。UE の書き出しは名前の始めの文字を小さくするので、大文字と小文字を区別しない。</summary>
    private sealed class Values{
        private readonly Dictionary<string,JsonElement> Items=new(StringComparer.OrdinalIgnoreCase);
        internal Values(JsonElement Settings){
            // 新しい方式の設定を後に読み、同じ名前があれば勝たせる。
            foreach(var Group in Settings.EnumerateObject().OrderBy(static Item=>Item.Name.StartsWith("Chaos",StringComparison.Ordinal))){
                foreach(var Item in Group.Value.EnumerateObject()){this.Items[Item.Name]=Item.Value;}
            }
        }
        internal float Number(string Name,float Fallback){
            var Dot=Name.IndexOf('.');
            if(Dot<0){
                if(this.Items.TryGetValue(Name,out var Found)&&Found.ValueKind==JsonValueKind.Number){return Found.GetSingle();}
                return Fallback;
            }
            return Part(this.Items.GetValueOrDefault(Name[..Dot]),Name[(Dot+1)..],Fallback);
        }
        internal string Text(string Name){
            if(this.Items.TryGetValue(Name,out var Found)&&Found.ValueKind==JsonValueKind.String){return Found.GetString()!;}
            return "";
        }
        internal bool Flag(string Name)=>this.Items.TryGetValue(Name,out var Found)&&Found.ValueKind==JsonValueKind.True;
        internal (float Low,float High) Range(string Name,float Fallback){
            var Found=this.Items.GetValueOrDefault(Name);
            return (Part(Found,"low",Fallback),Part(Found,"high",1f));
        }
        /// <summary>3 つの向きの平均。</summary>
        internal float Vector(string Name,float Fallback){
            var Found=this.Items.GetValueOrDefault(Name);
            return (Part(Found,"x",Fallback)+Part(Found,"y",Fallback)+Part(Found,"z",Fallback))/3f;
        }
        private static float Part(JsonElement Value,string Name,float Fallback){
            if(Value.ValueKind!=JsonValueKind.Object){return Fallback;}
            foreach(var Item in Value.EnumerateObject()){
                if(string.Equals(Item.Name,Name,StringComparison.OrdinalIgnoreCase)&&Item.Value.ValueKind==JsonValueKind.Number){return Item.Value.GetSingle();}
            }
            return Fallback;
        }
    }
}
