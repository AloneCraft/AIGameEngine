using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
namespace AIGameEngine.Engine.Content.Models;
internal ref partial struct ModelPayloadReader{
    internal static ModelMeshData ReadMesh(ReadOnlySpan<byte>Payload){
        var Reader=new ModelPayloadReader(Payload);
        Reader.RequireObject();
        var Max=ReadVector(ref Reader);
        var Bounds=new ModelBounds(ReadVector(ref Reader),Max);
        var Colors=Reader.ReadArray(ReadColors,sizeof(int));
        var Custom=Reader.ReadArray(ReadCustomStream);
        var DefaultMaterials=Reader.ReadArray(ReadInt,sizeof(int));
        var Indices=Reader.ReadArray(ReadUInt,sizeof(uint));
        ModelSkinInfluences?Influences;
        if(Reader.ReadPresence()){
            Influences=Reader.ReadInfluences();
        }else{
            Influences=null;
        }
        var Morphs=Reader.ReadArray(ReadMorph);
        var Name=Reader.ReadText();
        var Normals=Reader.ReadArray(ReadVector,3*sizeof(float));
        var Positions=Reader.ReadArray(ReadVector,3*sizeof(float));
        var Submeshes=Reader.ReadArray(ReadSubmesh,3*sizeof(int));
        var Tangents=Reader.ReadArray(ReadVector4,4*sizeof(float));
        var TextureCoordinates=Reader.ReadArray(ReadCoordinates,sizeof(int));
        if(!Reader.Remaining.IsEmpty){throw new InvalidDataException("Trailing model payload data.");}
        return new(Name,Positions,Normals,Tangents,TextureCoordinates,Colors,Indices,Submeshes,DefaultMaterials,Influences,Morphs,Custom,Bounds);
    }
    private static ModelCustomStream ReadCustomStream(ref ModelPayloadReader Reader){
        Reader.RequireObject();
        var Components=Reader.ReadInt32();
        var Semantic=Reader.ReadText();
        return new(Semantic,Components,Reader.ReadArray(ReadScalar,sizeof(float)));
    }
    private ModelSkinInfluences ReadInfluences(){
        var Joints=this.ReadArray(ReadUShort,sizeof(ushort));
        return new(Joints,this.ReadArray(ReadScalar,sizeof(float)));
    }
    private static ModelMorphTarget ReadMorph(ref ModelPayloadReader Reader){
        Reader.RequireObject();
        var DefaultWeight=Reader.ReadSingle();
        var InBetweens=Reader.ReadArray(ReadInBetween);
        var Name=Reader.ReadText();
        var Normals=Reader.ReadArray(ReadVector,3*sizeof(float));
        var Positions=Reader.ReadArray(ReadVector,3*sizeof(float));
        var Sparse=Reader.ReadArray(ReadInt,sizeof(int));
        var Tangents=Reader.ReadArray(ReadVector,3*sizeof(float));
        return new(Name,Sparse,Positions,Normals,Tangents,DefaultWeight,InBetweens);
    }
    private static ModelMorphInBetween ReadInBetween(ref ModelPayloadReader Reader){
        Reader.RequireObject();
        var Normals=Reader.ReadArray(ReadVector,3*sizeof(float));
        var Positions=Reader.ReadArray(ReadVector,3*sizeof(float));
        var Tangents=Reader.ReadArray(ReadVector,3*sizeof(float));
        return new(Reader.ReadSingle(),Positions,Normals,Tangents);
    }
    private static ModelSubmesh ReadSubmesh(ref ModelPayloadReader Reader)=>new(Reader.ReadInt32(),Reader.ReadInt32(),Reader.ReadInt32());
    private static ImmutableArray<Vector4>ReadColors(ref ModelPayloadReader Reader)=>Reader.ReadArray(ReadVector4,4*sizeof(float));
    private static ImmutableArray<Vector2>ReadCoordinates(ref ModelPayloadReader Reader)=>Reader.ReadArray(ReadVector2,2*sizeof(float));
    private static int ReadInt(ref ModelPayloadReader Reader)=>Reader.ReadInt32();
    private static uint ReadUInt(ref ModelPayloadReader Reader)=>BinaryPrimitives.ReadUInt32LittleEndian(Reader.Take(sizeof(uint)));
    private static ushort ReadUShort(ref ModelPayloadReader Reader)=>BinaryPrimitives.ReadUInt16LittleEndian(Reader.Take(sizeof(ushort)));
    private static Vector2 ReadVector2(ref ModelPayloadReader Reader)=>new(Reader.ReadSingle(),Reader.ReadSingle());
    private static Vector4 ReadVector4(ref ModelPayloadReader Reader){
        var W=Reader.ReadSingle();
        return new(Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle(),W);
    }
}
