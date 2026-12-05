using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
namespace AIGameEngine.Engine.Content.Models;
/// <summary>バイナリー v1 を、スキーマのメンバー名順に型付きデータへ復号する。</summary>
internal ref partial struct ModelPayloadReader{
    private ReadOnlySpan<byte>Remaining;
    private ModelPayloadReader(ReadOnlySpan<byte>Payload){this.Remaining=Payload;}
    internal static ModelAnimationClipData ReadClip(ReadOnlySpan<byte>Payload){
        var Reader=new ModelPayloadReader(Payload);
        Reader.RequireObject();
        var Curves=Reader.ReadArray(ReadCurve);
        var End=Reader.ReadSingle();
        var Events=Reader.ReadArray(ReadEvent);
        var Flags=BinaryPrimitives.ReadUInt32LittleEndian(Reader.Take(sizeof(uint)));
        var MorphWeights=Reader.ReadArray(ReadMorphWeight);
        var Name=Reader.ReadText();
        ModelRootMotion?Root;
        if(Reader.ReadPresence()){
            Root=Reader.ReadRootMotion();
        }else{
            Root=null;
        }
        var SourceFps=Reader.ReadSingle();
        var Start=Reader.ReadSingle();
        var Tracks=Reader.ReadArray(ReadTrack);
        if(!Reader.Remaining.IsEmpty){throw new InvalidDataException("Trailing model payload data.");}
        return new(Name,Start,End,SourceFps,Flags,Tracks,MorphWeights,Curves,Events,Root);
    }
    private static ModelCurve ReadCurve(ref ModelPayloadReader Reader){
        Reader.RequireObject();
        var Keys=Reader.ReadKeys(ReadScalar,sizeof(float));
        return new(Reader.ReadText(),Keys!);
    }
    private static ModelAnimationEvent ReadEvent(ref ModelPayloadReader Reader){
        Reader.RequireObject();
        var Name=Reader.ReadText();
        var Payload=Reader.ReadText();
        return new(Reader.ReadSingle(),Name,Payload);
    }
    private static ModelMorphWeightTrack ReadMorphWeight(ref ModelPayloadReader Reader){
        Reader.RequireObject();
        var Node=Reader.ReadInt32();
        var Target=Reader.ReadInt32();
        return new(Node,Target,Reader.ReadKeys(ReadScalar,sizeof(float))!);
    }
    private static ModelTransformTrack ReadTrack(ref ModelPayloadReader Reader){
        Reader.RequireObject();
        var Joint=Reader.ReadText();
        var Node=Reader.ReadInt32();
        var Rotation=Reader.ReadKeys(ReadQuaternion,4*sizeof(float));
        var Scale=Reader.ReadKeys(ReadVector,3*sizeof(float));
        var Translation=Reader.ReadKeys(ReadVector,3*sizeof(float));
        return new(Joint,Node,Translation,Rotation,Scale);
    }
    private ModelRootMotion ReadRootMotion(){
        var Node=this.ReadInt32();
        var Rotation=this.ReadKeys(ReadQuaternion,4*sizeof(float));
        var Translation=this.ReadKeys(ReadVector,3*sizeof(float));
        return new(Node,Translation!,Rotation!);
    }
    private ModelKeys<T>?ReadKeys<T>(ReadElement<T>ReadValue,int ValueBytes)where T:struct{
        if(!this.ReadPresence()){return null;}
        var InTangents=this.ReadArray(ReadValue,ValueBytes);
        var Interpolation=(ModelInterpolation)this.Take(1)[0];
        var OutTangents=this.ReadArray(ReadValue,ValueBytes);
        var Times=this.ReadArray(ReadScalar,sizeof(float));
        var Values=this.ReadArray(ReadValue,ValueBytes);
        return new(Times,Values,Interpolation,InTangents,OutTangents);
    }
    private delegate T ReadElement<T>(ref ModelPayloadReader Reader);
    private ImmutableArray<T>ReadArray<T>(ReadElement<T>ReadElement,int MinimumBytes=1){
        var Count=this.ReadCount(MinimumBytes);
        if(Count==0){return[];}
        int 選んだ値;
        if(MinimumBytes==1){
            選んだ値=Math.Min(Count,256);
        }else{
            選んだ値=Count;
        }
        var Values=ImmutableArray.CreateBuilder<T>(選んだ値);
        for(var Index=0;Index<Count;Index++){Values.Add(ReadElement(ref this));}
        if(Values.Count==Values.Capacity){
            return Values.MoveToImmutable();
        }else{
            return Values.ToImmutable();
        }
    }
    private string ReadText(){
        if(!this.ReadPresence()){return null!;}
        return ModelBinaryPayload.DecodeText(this.Take(this.ReadCount(1)));
    }
    private int ReadCount(int MinimumBytes){
        var Count=this.ReadInt32();
        if(Count<0||Count>this.Remaining.Length/MinimumBytes){throw new InvalidDataException("IMP803: invalid model collection or text length.");}
        return Count;
    }
    private void RequireObject(){
        if(!this.ReadPresence()){throw new InvalidDataException("Missing model payload object.");}
    }
    private bool ReadPresence()=>ModelBinaryPayload.ReadCanonicalBoolean(this.Take(1)[0]);
    private int ReadInt32()=>BinaryPrimitives.ReadInt32LittleEndian(this.Take(sizeof(int)));
    private float ReadSingle()=>ModelBinaryPayload.ReadCanonicalSingle(this.ReadInt32());
    private static float ReadScalar(ref ModelPayloadReader Reader)=>Reader.ReadSingle();
    private static Vector3 ReadVector(ref ModelPayloadReader Reader)=>new(Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle());
    private static Quaternion ReadQuaternion(ref ModelPayloadReader Reader){
        var W=Reader.ReadSingle();
        return new(Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle(),W);
    }
    private ReadOnlySpan<byte>Take(int Count){
        if(Count>this.Remaining.Length){throw new InvalidDataException("Truncated model payload.");}
        var Value=this.Remaining[..Count];
        this.Remaining=this.Remaining[Count..];
        return Value;
    }
}
