using System.Numerics;
using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>どの関節にどんな剛体を付けるか。骨格の形から決める。</summary>
internal sealed class RagdollBones {
    internal readonly record struct Bone(int Joint,int Parent,Vector3 Centre,Quaternion Turn,float Radius,float HalfHeight);
    internal readonly List<Bone>Items=[];
    internal readonly Entity[]Bodies;
    /// <summary>剛体を作らない骨の長さ（m）。</summary>
    private const float ShortBone=0.09f;
    /// <summary>重さの割合。体積のままだと足先が体の数百分の 1 になり、足だけで体を支えられない。平均との差を、この倍率までに収める。</summary>
    private const float MassSpread=2.5f;
    internal readonly float[]Shares;
    /// <summary>剛体から見た、関節の行列。</summary>
    internal readonly Matrix4x4[]JointInBody;
    internal readonly int Root;
    /// <summary>動きに付いたままの関節。無ければ −1。</summary>
    internal readonly int Anchor;
    private readonly string RootName;
    private readonly bool RootMoves;
    private readonly string Joints;
    /// <summary>同じ設定で作った骨の一覧か。違えば作り直す。</summary>
    internal bool IsFor(string?RootName,bool RootMoves,string?Joints)=>this.RootName==(RootName??"")&&this.RootMoves==RootMoves&&this.Joints==(Joints??"");
    internal RagdollBones(Skeleton Skeleton,string?RootName,float Thickness,bool RootMoves=false,string?Joints=null){
        var Model=new Matrix4x4[Skeleton.JointCount];
        Skeleton.ComputeModel(Skeleton.Rest,Model);
        this.Root=string.IsNullOrEmpty(RootName)?-1:Skeleton.IndexOf(RootName);
        if(this.Root<0&&!string.IsNullOrEmpty(RootName)){ throw new InvalidDataException($"The skeleton has no joint '{RootName}'."); }
        (this.RootName,this.RootMoves,this.Joints)=(RootName??"",RootMoves,Joints??"");
        var Chosen=this.Joints.Split('|',StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        this.Anchor=this.Root;
        if(RootMoves&&this.Root>=0){
            this.Anchor=Skeleton.ParentOf(this.Root);
            // 骨格のいちばん上は体ではないので、留め具にしない。
            if(this.Anchor>=0&&Skeleton.ParentOf(this.Anchor)<0){ this.Anchor=-1; }
        }
        var BoneOf=new int[Skeleton.JointCount];
        Array.Fill(BoneOf,-1);
        foreach(var Joint in Skeleton.ParentsFirstOrder){
            var Parent=Skeleton.ParentOf(Joint);
            // 骨格のいちばん上（足元の基準点）は、名指しされない限り体ではない。
            if(Parent<0){
                if(!Chosen.Contains(Skeleton.JointNames[Joint])){ continue; }
                Parent=Joint;
            }
            var ParentBone=BoneOf[Parent];
            if(this.Root>=0&&Joint!=this.Root&&Joint!=this.Anchor&&(ParentBone<0||Parent==this.Anchor&&this.Anchor!=this.Root)){ continue; }
            // 子が 1 つなら子まで、枝分かれするならいちばん遠い子へ、先端なら親の骨の続きへ伸びる骨とみなす。
            var From=Model[Joint].Translation;
            var To=Vector3.Zero;
            var Children=0;
            var Longest=0f;
            for(var Child=0;Child<Skeleton.JointCount;Child++){
                if(Skeleton.ParentOf(Child)!=Joint){ continue; }
                Children++;
                var Length2=Vector3.Distance(From,Model[Child].Translation);
                if(Length2>Longest){ Longest=Length2;To=Model[Child].Translation; }
            }
            if(Children==0){
                var Before=From-Model[Parent].Translation;
                To=From+(Before.LengthSquared()>1e-8f?Before*0.6f:Vector3.UnitY*0.1f);
            }
            var Along=To-From;
            var Length=Along.Length();
            // 短い骨（つま先や指など）は、親の骨にまとめる。
            var Skipped=Length<ShortBone&&ParentBone>=0;
            if(Chosen.Count>0){ Skipped=Length<1e-4f||!Chosen.Contains(Skeleton.JointNames[Joint]); }
            if(Skipped){ BoneOf[Joint]=ParentBone;continue; }
            var Radius=Math.Min(Math.Max(Length*Thickness*(Children>1?1.6f:1f),0.02f),Math.Max(Length*0.5f,0.01f));
            var Turn=TwoBoneIk.ToQuaternion(TwoBoneIk.FromTo(Vector3.UnitY,Along/Length));
            BoneOf[Joint]=this.Items.Count;
            this.Items.Add(new(Joint,ParentBone,(From+To)*0.5f,Turn,Radius,MathF.Max(Length*0.5f-Radius,0.005f)));
        }
        this.Bodies=new Entity[this.Items.Count];
        this.Shares=new float[this.Items.Count];
        var Volume=0f;
        foreach(var Item in this.Items){ Volume+=VolumeOf(Item); }
        var Total=0f;
        for(var Index=0;Index<this.Items.Count;Index++){ Total+=this.Shares[Index]=Math.Clamp(VolumeOf(this.Items[Index])/Volume*this.Items.Count,1f/MassSpread,MassSpread); }
        for(var Index=0;Index<this.Items.Count;Index++){ this.Shares[Index]/=Total; }
        this.JointInBody=new Matrix4x4[this.Items.Count];
        for(var Index=0;Index<this.Items.Count;Index++){
            var Item=this.Items[Index];
            Matrix4x4.Invert(Matrix4x4.CreateFromQuaternion(Item.Turn)*Matrix4x4.CreateTranslation(Item.Centre),out var Inverse);
            this.JointInBody[Index]=TwoBoneIk.RotationOf(Model[Item.Joint])*Matrix4x4.CreateTranslation(Model[Item.Joint].Translation)*Inverse;
        }
    }
    /// <summary>剛体が 1 つでも残っているか。</summary>
    internal bool AnyAlive(in Entities.World World){
        foreach(var Body in this.Bodies){
            if(World.IsAlive(Body)){ return true; }
        }
        return false;
    }
    private static float VolumeOf(in Bone Item)=>Item.Radius*Item.Radius*(Item.HalfHeight*2f+Item.Radius*1.333f);
    /// <summary>関節の行列から、剛体の置き方（モデルの座標）を求める。</summary>
    internal Matrix4x4 BodyPlace(int Index,ReadOnlySpan<Matrix4x4>Model){
        var Joint=Model[this.Items[Index].Joint];
        Matrix4x4.Invert(this.JointInBody[Index],out var BodyInJoint);
        return BodyInJoint*TwoBoneIk.RotationOf(Joint)*Matrix4x4.CreateTranslation(Joint.Translation);
    }
}
