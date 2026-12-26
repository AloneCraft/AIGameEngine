using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using CSharpGameEngine.Contracts;
namespace CSharpGameEngine.Content.Models;
/// <summary>
/// モデルv1の本体を、バイト列から直接レコードへ読む。数の並びはまとめて写す。
/// 項目は <see cref="ModelBinarySchema"/> と同じ名前順に並ぶ。名前付き引数は書いた順に評価されるので、その順に書く。
/// </summary>
internal ref struct ModelBinaryReader(ReadOnlySpan<byte> Bytes) {
    private delegate T Item<T>(ref ModelBinaryReader Reader);
    private static readonly UTF8Encoding Utf8=new(false,true);
    private ReadOnlySpan<byte> Left=Bytes;
    internal readonly bool AtEnd=>this.Left.IsEmpty;

    internal ModelMeshData? Mesh()=>!this.Boolean()?null:new(
        Bounds:new(Max:this.Vector3(),Min:this.Vector3()),
        Colors:this.Array(static(ref ModelBinaryReader Reader)=>Reader.Vectors4(),sizeof(int)),
        Custom:this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelCustomStream(Components:Reader.Int32(),Semantic:Reader.Text(),Values:Reader.Floats())),
        DefaultMaterials:this.Values<int>(),
        Indices:this.Values<uint>(),
        Influences:!this.Boolean()?null:new(JointIndices:this.Values<ushort>(),Weights:this.Floats()),
        Morphs:this.Array(static(ref ModelBinaryReader Reader)=>Reader.Morph()!),
        Name:this.Text(),
        Normals:this.Reals<Vector3>(),
        Positions:this.Reals<Vector3>(),
        Submeshes:this.Array(static(ref ModelBinaryReader Reader)=>new ModelSubmesh(FirstIndex:Reader.Int32(),IndexCount:Reader.Int32(),MaterialSlot:Reader.Int32()),3*sizeof(int)),
        Tangents:this.Vectors4(),
        TextureCoordinates:this.Array(static(ref ModelBinaryReader Reader)=>Reader.Reals<Vector2>(),sizeof(int)));
    internal ModelData? Model()=>!this.Boolean()?null:new(
        Avatars:this.Array(static(ref ModelBinaryReader Reader)=>Reader.Avatar()!),
        Materials:this.References(),
        Meshes:this.References(),
        Name:this.Text(),
        Nodes:this.Array(static(ref ModelBinaryReader Reader)=>Reader.Node()!),
        Origin:new(X:this.Int128(),Y:this.Int128(),Z:this.Int128()),
        RuntimeBlocks:this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelRuntimeBlock(Payload:Reader.Values<byte>(),Schema:Reader.Text())),
        Skeletons:this.References(),
        Skins:this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelSkinData(BindShape:Reader.Real<Matrix4x4>(),
            InverseBindMatrices:Reader.Reals<Matrix4x4>(),JointMap:Reader.Values<int>(),Name:Reader.Text(),SkeletonIndex:Reader.Int32())));
    internal ModelSkeletonData? Skeleton()=>!this.Boolean()?null:new(
        JointFlags:this.Values<byte>(),JointNames:this.Texts(),Name:this.Text(),ParentIndices:this.Values<int>(),
        Rest:this.Array(static(ref ModelBinaryReader Reader)=>Reader.Transform(),10*sizeof(float)),RootTransform:this.Real<Matrix4x4>());
    internal ModelAnimationClipData? Clip()=>!this.Boolean()?null:new(
        Curves:this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelCurve(Keys:Reader.FloatKeys()!,Name:Reader.Text())),
        EndSeconds:this.Real<float>(),
        Events:this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelAnimationEvent(Name:Reader.Text(),Payload:Reader.Text(),TimeSeconds:Reader.Real<float>())),
        Flags:this.UInt32(),
        MorphWeights:this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelMorphWeightTrack(NodeIndex:Reader.Int32(),TargetIndex:Reader.Int32(),Weights:Reader.FloatKeys()!)),
        Name:this.Text(),
        RootMotion:!this.Boolean()?null:new(NodeIndex:this.Int32(),Rotation:this.QuaternionKeys()!,Translation:this.Vector3Keys()!),
        SourceFramesPerSecond:this.Real<float>(),
        StartSeconds:this.Real<float>(),
        Tracks:this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelTransformTrack(JointName:Reader.Text(),NodeIndex:Reader.Int32(),
            Rotation:Reader.QuaternionKeys(),Scale:Reader.Vector3Keys(),Translation:Reader.Vector3Keys())));
    internal ModelLicenseData? License()=>!this.Boolean()?null:new(
        Confirmed:this.Boolean(),Credit:this.Text(),Kind:this.Text(),Restrictions:this.Texts(),SourceUrl:this.Text());

    private ModelMorphTarget? Morph()=>!this.Boolean()?null:new(
        DefaultWeight:this.Real<float>(),
        InBetweens:this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelMorphInBetween(Normals:Reader.Reals<Vector3>(),
            Positions:Reader.Reals<Vector3>(),Tangents:Reader.Reals<Vector3>(),Weight:Reader.Real<float>())),
        Name:this.Text(),Normals:this.Reals<Vector3>(),Positions:this.Reals<Vector3>(),SparseVertices:this.Values<int>(),Tangents:this.Reals<Vector3>());
    private ModelAvatarData? Avatar()=>!this.Boolean()?null:new(
        Bones:this.Array(static(ref ModelBinaryReader Reader)=>new ModelHumanBone(Bone:(HumanoidBone)Reader.Byte(),JointIndex:Reader.Int32()),1+sizeof(int)),
        HipsHeightMeters:this.Real<float>(),MappingSource:this.Text(),RestToReference:this.Quaternions(),RootNode:this.Int32(),SkeletonIndex:this.Int32());
    private ModelNodeData? Node()=>!this.Boolean()?null:new(
        Flags:this.UInt32(),Local:this.Transform(),MaterialSlots:this.Values<int>(),MeshIndex:this.Int32(),Name:this.Text(),ParentIndex:this.Int32(),SkinIndex:this.Int32());
    private ModelLocalTransform Transform()=>new(Rotation:Quaternion(this.Real<Quaternion>()),Scale:this.Vector3(),Translation:this.Vector3());
    private ImmutableArray<ModelReference> References()=>this.Array(static(ref ModelBinaryReader Reader)=>!Reader.Boolean()?null!:new ModelReference(Hash:Reader.Text(),Uri:Reader.Text()));

    private ModelKeys<float>? FloatKeys()=>!this.Boolean()?null:new(
        InTangents:this.Floats(),Interpolation:(ModelInterpolation)this.Byte(),OutTangents:this.Floats(),Times:this.Floats(),Values:this.Floats());
    private ModelKeys<Vector3>? Vector3Keys()=>!this.Boolean()?null:new(
        InTangents:this.Reals<Vector3>(),Interpolation:(ModelInterpolation)this.Byte(),OutTangents:this.Reals<Vector3>(),Times:this.Floats(),Values:this.Reals<Vector3>());
    private ModelKeys<Quaternion>? QuaternionKeys()=>!this.Boolean()?null:new(
        InTangents:this.Quaternions(),Interpolation:(ModelInterpolation)this.Byte(),OutTangents:this.Quaternions(),Times:this.Floats(),Values:this.Quaternions());

    private ReadOnlySpan<byte> Take(long Count){
        if(Count>this.Left.Length){ throw new InvalidDataException("Truncated model payload."); }
        var Part=this.Left[..(int)Count];
        this.Left=this.Left[(int)Count..];
        return Part;
    }
    private byte Byte()=>this.Take(1)[0];
    private int Int32()=>BinaryPrimitives.ReadInt32LittleEndian(this.Take(sizeof(int)));
    private uint UInt32()=>BinaryPrimitives.ReadUInt32LittleEndian(this.Take(sizeof(uint)));
    private Int128 Int128()=>BinaryPrimitives.ReadInt128LittleEndian(this.Take(16));
    private bool Boolean()=>this.Byte() switch { 0=>false,1=>true,_=>throw new InvalidDataException("Noncanonical boolean or presence marker.") };
    private int Count(){
        var Count=this.Int32();
        if(Count<0||Count>this.Left.Length){ throw new InvalidDataException("IMP803: invalid model collection or text length."); }
        return Count;
    }
    private string Text()=>!this.Boolean()?null!:Utf8.GetString(this.Take(this.Count()));
    private ImmutableArray<string> Texts()=>this.Array(static(ref ModelBinaryReader Reader)=>Reader.Text());
    /// <param name="Least">1 つが占める、最も少ないバイト数。壊れた個数で大きな配列を作る前に断る。</param>
    private ImmutableArray<T> Array<T>(Item<T> Read,int Least=1){
        var Count=this.Count();
        if((long)Count*Least>this.Left.Length){ throw new InvalidDataException("Truncated model payload."); }
        var Items=new T[Count];
        for(var Index=0;Index<Items.Length;Index++){ Items[Index]=Read(ref this); }
        return ImmutableCollectionsMarshal.AsImmutableArray(Items);
    }
    /// <summary>並びをそのまま写す。保存形式も、対応する実行環境のメモリーも、リトルエンディアンである。</summary>
    private T[] Copy<T>() where T:unmanaged{
        var Count=this.Count();
        var Part=this.Take((long)Count*Unsafe.SizeOf<T>());
        var Items=new T[Count];
        Part.CopyTo(MemoryMarshal.AsBytes(Items.AsSpan()));
        return Items;
    }
    private ImmutableArray<T> Values<T>() where T:unmanaged=>ImmutableCollectionsMarshal.AsImmutableArray(this.Copy<T>());
    private T[] CopyReals<T>() where T:unmanaged{
        var Items=this.Copy<T>();
        Check(MemoryMarshal.Cast<T,uint>(Items.AsSpan()));
        return Items;
    }
    /// <summary>X から順に並ぶ、float だけでできた型。</summary>
    private ImmutableArray<T> Reals<T>() where T:unmanaged=>ImmutableCollectionsMarshal.AsImmutableArray(this.CopyReals<T>());
    private ImmutableArray<float> Floats()=>this.Reals<float>();
    private T Real<T>() where T:unmanaged{
        var Value=MemoryMarshal.Read<T>(this.Take(Unsafe.SizeOf<T>()));
        Check(MemoryMarshal.Cast<T,uint>(new Span<T>(ref Value)));
        return Value;
    }
    private Vector3 Vector3()=>this.Real<Vector3>();
    // 名前順では W が先に来る。
    private static Quaternion Quaternion(Quaternion Stored)=>new(Stored.Y,Stored.Z,Stored.W,Stored.X);
    private ImmutableArray<Quaternion> Quaternions(){
        var Items=this.CopyReals<Quaternion>();
        foreach(ref var Value in Items.AsSpan()){ Value=Quaternion(Value); }
        return ImmutableCollectionsMarshal.AsImmutableArray(Items);
    }
    private ImmutableArray<Vector4> Vectors4(){
        var Items=this.CopyReals<Vector4>();
        foreach(ref var Value in Items.AsSpan()){ Value=new(Value.Y,Value.Z,Value.W,Value.X); }
        return ImmutableCollectionsMarshal.AsImmutableArray(Items);
    }
    /// <summary>有限の数だけを受け入れる。負の 0 は、同じ値に 2 通りの書き方ができるので断る。</summary>
    private static void Check(ReadOnlySpan<uint> Bits){
        const uint Infinity=0x7f800000,NegativeZero=0x80000000;
        while(Bits.Length>=Vector128<uint>.Count){
            var Four=Vector128.Create(Bits);
            if(Vector128.GreaterThanOrEqualAny(Four&Vector128.Create(~NegativeZero),Vector128.Create(Infinity))||Vector128.EqualsAny(Four,Vector128.Create(NegativeZero))){ break; }
            Bits=Bits[Vector128<uint>.Count..];
        }
        foreach(var Value in Bits){
            if((Value&~NegativeZero)>=Infinity){ throw new InvalidDataException("IMP102: nonfinite scalar."); }
            if(Value==NegativeZero){ throw new InvalidDataException("Noncanonical negative zero."); }
        }
    }
}
