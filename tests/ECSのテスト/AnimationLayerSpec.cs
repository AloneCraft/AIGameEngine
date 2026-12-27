using System.Collections.Immutable;
using System.Numerics;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Runtime.Animation;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>動きの合図と、姿勢の重ね合わせの計算。</summary>
public sealed class AnimationLayerSpec {
    /// <summary>根→腰→胸→手。腰から脚も伸びる。</summary>
    private static Skeleton Body()=>Skeleton.FromModel(new("体",["root","hips","chest","hand","leg"],[-1,0,1,2,1],
            [..Enumerable.Repeat(new ModelLocalTransform(new(0,1,0),Quaternion.Identity,Vector3.One),5)],[..new byte[5]],Matrix4x4.Identity),
        new("皮",0,[0,1,2,3,4],[..Enumerable.Repeat(Matrix4x4.Identity,5)],Matrix4x4.Identity));
    private static Quaternion Turn(float Degrees)=>Quaternion.CreateFromAxisAngle(Vector3.UnitZ,Degrees*MathF.PI/180);
    private static void Same(Quaternion Expected,Quaternion Actual)=>Assert.True(MathF.Abs(Quaternion.Dot(Expected,Actual))>0.99999f,$"{Actual} is not {Expected}");
    private static string[]Collected(ImmutableArray<AnimationNotify>Notifies,float Duration,float From,float Delta,bool Loop){
        var Output=new List<AnimationNotify>();
        AnimationNotifies.Collect(Notifies.AsSpan(),Duration,From,Delta,Loop,Output);
        return [..Output.Select(static Item=>Item.Name)];
    }

    [Fact]public void Parse(){
        {
            // 時刻の順に並び、付け足しの文字は | の後に書く
            var Result=AnimationNotifies.Parse(" 当たり@0.5|右 ; 足音@0.25;");
            Assert.Equal([new AnimationNotify(0.25f,"足音",""),new AnimationNotify(0.5f,"当たり","右")],Result.ToArray());
            Assert.Empty(AnimationNotifies.Parse(""));
            Assert.Empty(AnimationNotifies.Parse(null));
        }
        {
            // 時刻が無い、名前が無い、負の時刻は受け付けない
            foreach(var Text in new[]{"足音","@0.5","足音@","足音@-1","足音@abc"}){ Assert.Throws<InvalidDataException>(()=>AnimationNotifies.Parse(Text)); }
        }
    }

    [Fact]public void Collect(){
        var Notifies=AnimationNotifies.Parse("頭@0;中@0.5;尾@1");
        {
            // 進んだ区間の初めは含み、終わりは含まない
            Assert.Equal(["頭"],Collected(Notifies,1,0,0.5f,true));
            Assert.Equal(["中"],Collected(Notifies,1,0.5f,0.25f,true));
        }
        {
            // 繰り返しでは、端に着いたときに長さちょうどの合図を出してから、次の回の合図を出す
            Assert.Equal(["尾","頭"],Collected(Notifies,1,0.75f,0.5f,true));
        }
        {
            // どう刻んでも、1 回ごとに 1 度だけ出る
            foreach(var Step in new[]{1f/144,1f/60,1f/30,0.3f,2.5f}){
                var Count=new Dictionary<string,int>{["頭"]=0,["中"]=0,["尾"]=0};
                var Time=0f;
                var Total=0f;
                while(Total<10f){
                    var Delta=Math.Min(Step,10f-Total);
                    foreach(var Name in Collected(Notifies,1,Time,Delta,true)){ Count[Name]++; }
                    Total+=Delta;
                    Time=(Time+Delta)%1f;
                }
                Assert.InRange(Count["中"],10,10);
                Assert.InRange(Count["頭"],10,11);
                Assert.InRange(Count["尾"],9,10);
                Assert.InRange(Count["頭"]-Count["尾"],0,1);
            }
        }
        {
            // 繰り返さない動きは、終わりに着いたときに終わりの合図を出し、その後は何も出さない
            Assert.Equal(["中","尾"],Collected(Notifies,1,0.5f,0.75f,false));
            Assert.Empty(Collected(Notifies,1,1,0.5f,false));
        }
        {
            // 逆向き
            Assert.Equal(["中","頭"],Collected(Notifies,1,0.75f,-0.75f,false));
            Assert.Empty(Collected(Notifies,1,0,-0.5f,false));
            Assert.Equal(["中"],Collected(Notifies,1,0.75f,-0.5f,true));
        }
        {
            // 進まない、長さが無い
            Assert.Empty(Collected(Notifies,1,0,0,true));
            Assert.Empty(Collected(Notifies,0,0,1,true));
        }
    }

    [Fact]public void Bind(){
        // ファイルの合図は、動きの初めからの秒になる。範囲の外は捨てる
        var Keys=new ModelKeys<Vector3>([1f,3f],[Vector3.Zero,Vector3.One],ModelInterpolation.Linear,[],[]);
        var Clip=AnimationClip.Bind(new("歩く",1,3,30,0,[new("root",0,Keys,null,null)],[],[],[new(2.5f,"後","b"),new(1.5f,"先",""),new(0.5f,"前",""),new(3.5f,"外","")],null),Body());
        Assert.Equal([new AnimationNotify(0.5f,"先",""),new AnimationNotify(1.5f,"後","b")],Clip.Notifies.ToArray());
    }

    [Fact]public void Mask(){
        var Skeleton=Body();
        {
            // 名前の関節と、その先の全部
            Assert.Equal([false,false,true,true,false],PoseLayers.Mask(Skeleton,"chest"));
            Assert.Equal([false,false,false,true,true],PoseLayers.Mask(Skeleton," hand ; leg "));
        }
        {
            Assert.Equal([true,true,true,true,true],PoseLayers.Mask(Skeleton,""));
            Assert.Throws<InvalidDataException>(()=>PoseLayers.Mask(Skeleton,"tail"));
        }
    }

    [Fact]public void Override(){
        var Skeleton=Body();
        var Base=Skeleton.Rest.ToArray();
        var Layer=Skeleton.Rest.ToArray();
        foreach(ref var Joint in Layer.AsSpan()){ Joint.Rotation=Turn(90); }
        PoseLayers.Override(Base,Layer,PoseLayers.Mask(Skeleton,"chest"),1);
        Same(Quaternion.Identity,Base[1].Rotation);
        Same(Turn(90),Base[2].Rotation);
        Same(Turn(90),Base[3].Rotation);
        Base=Skeleton.Rest.ToArray();
        PoseLayers.Override(Base,Layer,PoseLayers.Mask(Skeleton,""),0.5f);
        Same(Turn(45),Base[0].Rotation);
    }

    [Fact]public void Add(){
        var Skeleton=Body();
        var Base=Skeleton.Rest.ToArray();
        var Reference=Skeleton.Rest.ToArray();
        var Layer=Skeleton.Rest.ToArray();
        // 基準から 30 度と 0.5 m の差を、40 度曲がった姿勢に足す
        Base[2].Rotation=Turn(40);
        Base[2].Scale=new(2,2,2);
        Reference[2].Rotation=Turn(10);
        Layer[2].Rotation=Turn(40);
        Layer[2].Translation+=new Vector3(0.5f,0,0);
        Layer[2].Scale=new(3,3,3);
        var Full=(JointPose[])Base.Clone();
        PoseLayers.Add(Full,Layer,Reference,PoseLayers.Mask(Skeleton,"chest"),1);
        Same(Turn(70),Full[2].Rotation);
        Assert.Equal(new Vector3(0.5f,1,0),Full[2].Translation);
        Assert.Equal(new Vector3(6,6,6),Full[2].Scale);
        Same(Quaternion.Identity,Full[1].Rotation);
        var Half=(JointPose[])Base.Clone();
        PoseLayers.Add(Half,Layer,Reference,PoseLayers.Mask(Skeleton,"chest"),0.5f);
        Same(Turn(55),Half[2].Rotation);
        Assert.Equal(new Vector3(0.25f,1,0),Half[2].Translation);
        Assert.Equal(new Vector3(4,4,4),Half[2].Scale);
    }
}
