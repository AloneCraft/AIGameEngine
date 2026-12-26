using System.Collections.Immutable;
using System.Numerics;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Runtime.Animation;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>力が抜ける体の、剛体を付ける関節の選び方。</summary>
public sealed class RagdollBonesSpec {
    /// <summary>足元の基準点→腰→胸→腕→指 と伸び、腰から脚が分かれる骨格。</summary>
    private static Skeleton Body(){
        string[]Names=["root","hips","chest","arm","finger","leg"];
        int[]Parents=[-1,0,1,2,3,1];
        Vector3[]Offsets=[Vector3.Zero,new(0,1,0),new(0,0.5f,0),new(0.4f,0,0),new(0.4f,0,0),new(0,-0.5f,0)];
        return Skeleton.FromModel(new("体",[..Names],[..Parents],[..Offsets.Select(static Offset=>new ModelLocalTransform(Offset,Quaternion.Identity,Vector3.One))],[..new byte[6]],Matrix4x4.Identity),
            new("皮",0,[0,1,2,3,4,5],[..Enumerable.Repeat(Matrix4x4.Identity,6)],Matrix4x4.Identity));
    }
    private static string[]Names(Skeleton Skeleton,RagdollBones Bones)=>[..Bones.Items.Select(Item=>Skeleton.JointNames[Item.Joint]).Order(StringComparer.Ordinal)];
    private static string Parent(Skeleton Skeleton,RagdollBones Bones,string Name){
        var Item=Bones.Items.Single(Item=>Skeleton.JointNames[Item.Joint]==Name);
        if(Item.Parent<0){ return ""; }
        return Skeleton.JointNames[Bones.Items[Item.Parent].Joint];
    }

    [Fact]public void Items(){
        var Skeleton=Body();
        {
            // 何も決めなければ、足元の基準点のほかの全部。留め具は無い。
            var Bones=new RagdollBones(Skeleton,"",0.22f);
            Assert.Equal(["arm","chest","finger","hips","leg"],Names(Skeleton,Bones));
            Assert.Equal(-1,Bones.Anchor);
            Assert.Equal(1f,Bones.Shares.Sum(),4);
        }
        {
            // 始めの関節を決めると、そこから先だけになり、始めの関節が動きに付いたまま残る。
            var Bones=new RagdollBones(Skeleton,"chest",0.22f);
            Assert.Equal(["arm","chest","finger"],Names(Skeleton,Bones));
            Assert.Equal(Skeleton.IndexOf("chest"),Bones.Anchor);
        }
        {
            // 始めの関節も動かすなら、その親を留め具として足す。親から分かれるほかの骨は入れない。
            var Bones=new RagdollBones(Skeleton,"chest",0.22f,true);
            Assert.Equal(["arm","chest","finger","hips"],Names(Skeleton,Bones));
            Assert.Equal(Skeleton.IndexOf("hips"),Bones.Anchor);
            Assert.Equal("hips",Parent(Skeleton,Bones,"chest"));
        }
        {
            // 親が足元の基準点しか無ければ、留め具なしで全部が動く。
            var Bones=new RagdollBones(Skeleton,"hips",0.22f,true);
            Assert.Equal(["arm","chest","finger","hips","leg"],Names(Skeleton,Bones));
            Assert.Equal(-1,Bones.Anchor);
        }
        {
            // 名指しすると、その関節だけになる。飛ばした関節の先は、残った近い親へつなぐ。大文字と小文字は区別しない。
            var Bones=new RagdollBones(Skeleton,"",0.22f,false,"Hips|arm");
            Assert.Equal(["arm","hips"],Names(Skeleton,Bones));
            Assert.Equal("hips",Parent(Skeleton,Bones,"arm"));
        }
        {
            // 足元の基準点は、名指ししたときだけ剛体になる。
            var Bones=new RagdollBones(Skeleton,"",0.22f,false,"root|hips");
            Assert.Equal(["hips","root"],Names(Skeleton,Bones));
            Assert.Equal("",Parent(Skeleton,Bones,"root"));
        }
        Assert.Throws<InvalidDataException>(()=>new RagdollBones(Skeleton,"無い",0.22f));
    }

    [Fact]public void IsFor(){
        var Bones=new RagdollBones(Body(),null,0.22f,true,"hips|arm");
        Assert.True(Bones.IsFor("",true,"hips|arm"));
        Assert.False(Bones.IsFor("hips",true,"hips|arm"));
        Assert.False(Bones.IsFor("",false,"hips|arm"));
        Assert.False(Bones.IsFor("",true,null));
    }

    [Fact]public void BodyPlace(){
        // 静止した姿勢なら、剛体は、関節と次の関節の真ん中に来る。
        var Skeleton=Body();
        var Bones=new RagdollBones(Skeleton,"",0.22f);
        var Model=new Matrix4x4[Skeleton.JointCount];
        Skeleton.ComputeModel(Skeleton.Rest,Model);
        var Index=Bones.Items.FindIndex(Item=>Skeleton.JointNames[Item.Joint]=="arm");
        var Middle=(Model[Skeleton.IndexOf("arm")].Translation+Model[Skeleton.IndexOf("finger")].Translation)*0.5f;
        Assert.True(Vector3.Distance(Middle,Bones.BodyPlace(Index,Model).Translation)<1e-4f);
    }
}
