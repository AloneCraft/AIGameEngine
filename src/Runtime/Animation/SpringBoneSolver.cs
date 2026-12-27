using System.Numerics;
using CSharpGameEngine.Content.Models;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>
/// 揺れものの計算（VRM のばね骨の参照実装と同じ手順）。骨の先端の点が、勢い、元の向きへ戻る力、重力で動き、
/// 骨はその点の方へ回る。長さは変わらない。1/60 秒の固定の刻みで進めるので、画面の更新の速さで揺れ方が変わらない。
/// 姿勢は変えず、受け取った姿勢から行列を作る。
/// </summary>
internal sealed class SpringBoneSolver {
    internal const float Step=1f/60f;
    private const int MaximumSteps=6;
    private const float VirtualLength=0.07f;
    private sealed class Spring {
        internal required ModelSpringJoint Data;
        internal required Vector3 Axis;
        internal required int Center;
        internal required (int Joint,Vector3 Offset,Vector3 Tail,float Radius)[]Colliders;
        internal Vector3 Current;
        internal Vector3 Prior;
    }
    private readonly Skeleton Skeleton;
    private readonly Spring?[]Springs;
    private readonly JointPose[]Turned;
    private bool Started;
    private float Waiting;
    /// <summary>計算できる骨の数。</summary>
    internal int Count{ get;}
    internal SpringBoneSolver(Skeleton Skeleton,ModelSpringBones Data,IReadOnlyList<string>NodeNames){
        this.Skeleton=Skeleton;
        this.Springs=new Spring?[Skeleton.JointCount];
        this.Turned=new JointPose[Skeleton.JointCount];
        var Rest=new Matrix4x4[Skeleton.JointCount];
        Skeleton.ComputeModel(Skeleton.Rest,Rest);
        int Joint(int Node){
            if(Node<0||Node>=NodeNames.Count){ return -1; }
            return Skeleton.IndexOf(NodeNames[Node]);
        }
        foreach(var Source in Data.Joints){
            var Index=Joint(Source.Node);
            if(Index<0||this.Springs[Index] is not null||!Matrix4x4.Invert(Rest[Index],out var ToJoint)){ continue; }
            Vector3 End;
            if(Source.Tail>=0){
                var Tail=Joint(Source.Tail);
                if(Tail<0){ continue; }
                End=Rest[Tail].Translation;
            } else {
                var Parent=Skeleton.ParentOf(Index);
                var Along=Parent<0?-Vector3.UnitY:Rest[Index].Translation-Rest[Parent].Translation;
                if(Along.LengthSquared()<1e-12f){ Along=-Vector3.UnitY; }
                End=Rest[Index].Translation+Vector3.Normalize(Along)*VirtualLength;
            }
            var Axis=Vector3.Transform(End,ToJoint);
            if(Axis.LengthSquared()<1e-12f){ continue; }
            List<(int,Vector3,Vector3,float)>Colliders=[];
            foreach(var Number in Source.Colliders){
                if(Number<0||Number>=Data.Colliders.Length){ continue; }
                var Collider=Data.Colliders[Number];
                var On=Joint(Collider.Node);
                if(On>=0){ Colliders.Add((On,Collider.Offset,Collider.Tail,Collider.Radius)); }
            }
            this.Springs[Index]=new(){ Data=Source,Axis=Axis,Center=Joint(Source.Center),Colliders=[..Colliders] };
            this.Count++;
        }
    }
    /// <summary>揺れを忘れて、次の更新で静止した向きから始める。</summary>
    internal void Reset(){
        this.Started=false;
        this.Waiting=0f;
    }
    /// <param name="Pose">この描画フレームの姿勢。揺れる骨の向きは、静止した向きから求め直す。</param>
    /// <param name="Moved">前のフレームのモデルの座標から今の座標への変換。モデルを動かした分が揺れになる。</param>
    /// <param name="ToModel">世界の向きと長さから、モデルの座標の向きと長さへ。</param>
    /// <param name="Down">重力の向き（世界の座標）。</param>
    internal void Advance(ReadOnlySpan<JointPose>Pose,in Matrix4x4 Moved,in Matrix4x4 ToModel,Vector3 Down,float Seconds,float Stiffness,Span<Matrix4x4>Model,Span<Matrix4x4>Palette){
        Pose[..this.Turned.Length].CopyTo(this.Turned);
        if(Moved!=Matrix4x4.Identity){
            foreach(var Spring in this.Springs){
                // 基準の骨がある揺れは、基準から見た位置で持つので、モデルが動いても変わらない。
                if(Spring is null||Spring.Center>=0){ continue; }
                Spring.Current=Vector3.Transform(Spring.Current,Moved);
                Spring.Prior=Vector3.Transform(Spring.Prior,Moved);
            }
        }
        var Fall=Down.LengthSquared()>0f?Vector3.Normalize(Down):-Vector3.UnitY;
        var World=TwoBoneIk.FromTo(-Vector3.UnitY,Fall);
        var Scale=Vector3.TransformNormal(Vector3.UnitX,ToModel).Length();
        this.Waiting=MathF.Min(this.Waiting+Seconds,MaximumSteps*Step);
        var Steps=(int)(this.Waiting/Step+0.001f);
        this.Waiting=MathF.Max(0f,this.Waiting-Steps*Step);
        // 当たりの相手は、揺れる前の姿勢の場所を使う。
        this.Skeleton.ComputeModel(this.Turned,Model);
        for(var Round=0;Round<Math.Max(1,Steps);Round++){
            this.Pass(Pose,Model,Round<Steps,World,ToModel,Scale,Stiffness);
        }
        this.Started=true;
        this.Skeleton.ComputePalette(this.Turned,Model,Palette);
    }
    private void Pass(ReadOnlySpan<JointPose>Pose,Span<Matrix4x4>Model,bool Integrate,Matrix4x4 World,in Matrix4x4 ToModel,float Scale,float Stiffness){
        foreach(var Joint in this.Skeleton.ParentsFirstOrder){
            var Parent=this.Skeleton.ParentOf(Joint);
            var Above=Parent<0?this.Skeleton.RootTransform:Model[Parent];
            if(this.Springs[Joint] is { } Spring){
                var Rest=Pose[Joint];
                Rest.Rotation=this.Skeleton.Rest[Joint].Rotation;
                var Still=Rest.ToMatrix()*Above;
                var Head=Still.Translation;
                var Axis=Vector3.Transform(Spring.Axis,Still)-Head;
                var Length=Axis.Length();
                if(Length>1e-6f){
                    Axis/=Length;
                    var Space=Spring.Center>=0?Model[Spring.Center]:Matrix4x4.Identity;
                    if(!this.Started){
                        var At=Head+Axis*Length;
                        if(Spring.Center>=0&&Matrix4x4.Invert(Space,out var Into)){ At=Vector3.Transform(At,Into); }
                        Spring.Current=At;
                        Spring.Prior=At;
                    }
                    var Current=Spring.Center>=0?Vector3.Transform(Spring.Current,Space):Spring.Current;
                    if(Integrate){
                        var Prior=Spring.Center>=0?Vector3.Transform(Spring.Prior,Space):Spring.Prior;
                        var Data=Spring.Data;
                        var Pull=Vector3.TransformNormal(Vector3.TransformNormal(Data.Direction,World)*(Data.Sag*Step),ToModel);
                        var Next=Current+(Current-Prior)*(1f-Math.Clamp(Data.Drag,0f,1f))+Axis*(Data.Stiffness*Stiffness*Step*Scale)+Pull;
                        Next=Keep(Head,Next,Length,Axis);
                        foreach(var (On,Offset,End,Radius) in Spring.Colliders){
                            var Start=Vector3.Transform(Offset,Model[On]);
                            var Along=Vector3.Transform(End,Model[On])-Start;
                            var Squared=Along.LengthSquared();
                            var Near=Squared>0f?Start+Along*Math.Clamp(Vector3.Dot(Next-Start,Along)/Squared,0f,1f):Start;
                            var Apart=Next-Near;
                            var Distance=Apart.Length();
                            var Least=(Radius+Data.Radius)*Scale;
                            if(Distance<Least&&Distance>1e-6f){ Next=Keep(Head,Near+Apart*(Least/Distance),Length,Axis); }
                        }
                        var Back=Matrix4x4.Identity;
                        if(Spring.Center>=0){ Matrix4x4.Invert(Space,out Back); }
                        Spring.Prior=Vector3.Transform(Current,Back);
                        Spring.Current=Vector3.Transform(Next,Back);
                        Current=Next;
                    }
                    var To=Current-Head;
                    if(To.LengthSquared()>1e-12f){
                        var Parental=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Above));
                        var Turn=TwoBoneIk.ToQuaternion(TwoBoneIk.FromTo(Axis,Vector3.Normalize(To)));
                        var Swung=Quaternion.Concatenate(Quaternion.Concatenate(Rest.Rotation,Parental),Turn);
                        this.Turned[Joint].Rotation=Quaternion.Normalize(Quaternion.Concatenate(Swung,Quaternion.Inverse(Parental)));
                    }
                }
            }
            Model[Joint]=this.Turned[Joint].ToMatrix()*Above;
        }
    }
    /// <summary>付け根からの長さを保つ。</summary>
    private static Vector3 Keep(Vector3 Head,Vector3 Tail,float Length,Vector3 Fallback){
        var Out=Tail-Head;
        var Size=Out.Length();
        if(Size<1e-6f){ return Head+Fallback*Length; }
        return Head+Out*(Length/Size);
    }
}
