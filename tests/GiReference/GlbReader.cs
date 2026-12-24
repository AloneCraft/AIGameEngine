using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace AIGameEngine.GiReference;

/// <summary>
/// GLB の形を、最初の姿勢（動きを再生していない状態）の三角形にする。色を貼った材質には対応しない。
/// glTF は手前が +F なので、エンジンの向きに合わせて前後を逆にする。
/// </summary>
internal static class GlbReader{
    internal static IEnumerable<Shape> Read(string FullPath,Vector At,Matrix Axes){
        var Data=File.ReadAllBytes(FullPath);
        var TextSize=BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(12));
        var Root=JsonNode.Parse(Data.AsSpan(20,TextSize))!;
        var Buffer=20+TextSize+8;
        var Places=Root["nodes"]!.AsArray().Select(static _=>(Vector.Zero,Matrix.Identity)).ToArray();
        void Walk(int Index,Vector Origin,Matrix Turn){
            var Node=Root["nodes"]![Index]!;
            if(Node["matrix"]is not null){throw new InvalidDataException(FullPath+": matrix で置いた物には対応していません。");}
            Vector Triple(string Name,double Fallback){
                if(Node[Name]is not JsonArray Values){return Vector.Gray(Fallback);}
                return new((double)Values[0]!,(double)Values[1]!,(double)Values[2]!);
            }
            Origin+=Turn*Triple("translation",0);
            if(Node["rotation"]is JsonArray Q){Turn*=Matrix.Rotation((double)Q[0]!,(double)Q[1]!,(double)Q[2]!,(double)Q[3]!);}
            Turn*=Matrix.Scale(Triple("scale",1));
            Places[Index]=(Origin,Turn);
            foreach(var Child in Node["children"]?.AsArray()??[]){Walk((int)Child!,Origin,Turn);}
        }
        foreach(var Index in Root["scenes"]![(int?)Root["scene"]??0]!["nodes"]!.AsArray()){Walk((int)Index!,Vector.Zero,Matrix.Identity);}

        double[][] Numbers(int Accessor){
            var Item=Root["accessors"]![Accessor]!;
            var View=Root["bufferViews"]![(int)Item["bufferView"]!]!;
            var Kind=(int)Item["componentType"]!;
            var Width=(string)Item["type"]! switch{"SCALAR"=>1,"VEC2"=>2,"VEC3"=>3,"VEC4"=>4,"MAT4"=>16,var Other=>throw new InvalidDataException(FullPath+": 対応していない値の形です: "+Other)};
            var Size=Kind switch{5121=>1,5123=>2,5125 or 5126=>4,_=>throw new InvalidDataException(FullPath+": 対応していない値の種類です: "+Kind)};
            var Start=Buffer+((int?)View["byteOffset"]??0)+((int?)Item["byteOffset"]??0);
            var Step=(int?)View["byteStride"]??Size*Width;
            double One(int Place){
                var Bytes=Data.AsSpan(Place);
                switch(Kind){
                    case 5121:return Bytes[0];
                    case 5123:return BinaryPrimitives.ReadUInt16LittleEndian(Bytes);
                    case 5125:return BinaryPrimitives.ReadUInt32LittleEndian(Bytes);
                    default:return BinaryPrimitives.ReadSingleLittleEndian(Bytes);
                }
            }
            return [..Enumerable.Range(0,(int)Item["count"]!).Select(Row=>Enumerable.Range(0,Width).Select(Column=>One(Start+Row*Step+Column*Size)).ToArray())];
        }

        for(var Index=0;Index<Places.Length;Index++){
            var Node=Root["nodes"]![Index]!;
            if(Node["mesh"]is not { } Mesh){continue;}
            (Vector Origin,Matrix Turn)[] Joints=[Places[Index]];
            if(Node["skin"]is { } Skin){
                var Bones=Root["skins"]![(int)Skin]!;
                var Inverse=Numbers((int)Bones["inverseBindMatrices"]!);
                Joints=[..Bones["joints"]!.AsArray().Select((Bone,Number)=>{
                    var M=Inverse[Number];
                    var (Origin,Turn)=Places[(int)Bone!];
                    return (Origin+Turn*new Vector(M[12],M[13],M[14]),Turn*new Matrix(new(M[0],M[1],M[2]),new(M[4],M[5],M[6]),new(M[8],M[9],M[10])));
                })];
            }
            foreach(var Part in Root["meshes"]![(int)Mesh]!["primitives"]!.AsArray()){
                if(((int?)Part!["mode"]??4)!=4){throw new InvalidDataException(FullPath+": 三角形だけに対応しています。");}
                var Attributes=Part["attributes"]!;
                var Positions=Numbers((int)Attributes["POSITION"]!);
                var Normals=Numbers((int)Attributes["NORMAL"]!);
                double[][]?Bones=null,Weights=null;
                if(Node["skin"]is not null){
                    Bones=Numbers((int)Attributes["JOINTS_0"]!);
                    Weights=Numbers((int)Attributes["WEIGHTS_0"]!);
                }
                static Vector Flip(Vector Value)=>new(Value.X,Value.Y,-Value.Z);
                var Turned=Axes.Inverted().Transposed;
                (Vector Position,Vector Normal) Corner(int Number){
                    var (P,N)=(new Vector(Positions[Number][0],Positions[Number][1],Positions[Number][2]),new Vector(Normals[Number][0],Normals[Number][1],Normals[Number][2]));
                    Vector Place=default,Facing=default;
                    for(var Slot=0;Slot<4;Slot++){
                        var (Joint,Weight)=(0,1d);
                        if(Bones is not null){(Joint,Weight)=((int)Bones[Number][Slot],Weights![Number][Slot]);}else if(Slot>0){break;}
                        if(Weight==0){continue;}
                        var (Origin,Turn)=Joints[Joint];
                        Place+=(Origin+Turn*P)*Weight;
                        Facing+=Turn.Inverted().Transposed*N*Weight;
                    }
                    return (At+Axes*Flip(Place),(Turned*Flip(Facing)).Normalized);
                }
                var Look=MaterialOf(Root,(int?)Part["material"],FullPath);
                var Order=Numbers((int)Part["indices"]!);
                for(var I=0;I+2<Order.Length;I+=3){
                    var (A,B,C)=(Corner((int)Order[I][0]),Corner((int)Order[I+1][0]),Corner((int)Order[I+2][0]));
                    if(Vector.Cross(B.Position-A.Position,C.Position-A.Position).IsZero){continue;}
                    yield return new Patch(A.Position,B.Position-A.Position,C.Position-A.Position,true,Look,[A.Normal,B.Normal,C.Normal]);
                }
            }
        }
    }

    private static Material MaterialOf(JsonNode Root,int?Index,string FullPath){
        if(Index is not { } Number){return new(Vector.One,1,1);}
        var Source=Root["materials"]![Number]!;
        var Pbr=Source["pbrMetallicRoughness"]as JsonObject??[];
        if(Source["normalTexture"]is not null||Source["emissiveTexture"]is not null||Pbr["baseColorTexture"]is not null||Pbr["metallicRoughnessTexture"]is not null||Source["emissiveFactor"]is not null||Source["extensions"]is not null){
            throw new InvalidDataException(FullPath+": 絵を貼った材質と、光る材質には対応していません。");
        }
        var Color=Vector.One;
        if(Pbr["baseColorFactor"]is JsonArray Values){Color=new((double)Values[0]!,(double)Values[1]!,(double)Values[2]!);}
        return new(Color,(double?)Pbr["roughnessFactor"]??1,(double?)Pbr["metallicFactor"]??1);
    }
}
