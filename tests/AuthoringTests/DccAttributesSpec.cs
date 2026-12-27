using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccAttributesSpec {
    private static DccAttributeSchema CreateStandardSchema(){
        var Schema=new DccAttributeSchema();
        Schema.Register(new DccAttributeDescriptor("Wear",DccAttributeScope.Face,DccAttributeKind.Float,RuntimeVisible:true));
        Schema.Register(new DccAttributeDescriptor("PhysicsMaterial",DccAttributeScope.Face,DccAttributeKind.String,RuntimeVisible:true));
        Schema.Register(new DccAttributeDescriptor("Color",DccAttributeScope.Point,DccAttributeKind.Vec3,RuntimeVisible:true));
        Schema.Register(new DccAttributeDescriptor("AuthorNote",DccAttributeScope.Detail,DccAttributeKind.String,RuntimeVisible:false));
        Schema.Register(new DccAttributeDescriptor("Velocity",DccAttributeScope.Note,DccAttributeKind.Int,RuntimeVisible:true));
        return Schema;
    }

    [Fact,Trait("Category","Unit")]public void SetAndGet_EnforcesTypedSchema(){
        var Schema=CreateStandardSchema();
        var Table=new DccAttributeTable(Schema);
        var Element=DccElementId.FromName("Door","Face0");
        {
            //登録済みの型に合う値は読み書きできる
            Table.Set(Element,"Wear",0.35f);
            Table.Set(Element,"PhysicsMaterial","Wood");
            Table.Set(Element,"Color",new Vector3(0.8f,0.6f,0.4f));
            Table.Set(Element,"Velocity",96);
            Assert.Equal(0.35f,Table.Get<float>(Element,"Wear"),5);
            Assert.Equal("Wood",Table.Get<string>(Element,"PhysicsMaterial"));
            Assert.Equal(new Vector3(0.8f,0.6f,0.4f),Table.Get<Vector3>(Element,"Color"));
            Assert.Equal(96,Table.Get<int>(Element,"Velocity"));
        }
        {
            //未登録名や型不一致は例外で弾く
            Assert.Throws<KeyNotFoundException>(()=>Table.Set(Element,"UnknownAttr",1.0f));
            Assert.Throws<ArgumentException>(()=>Table.Set(Element,"Wear","not-a-float"));
            Assert.Throws<ArgumentException>(()=>Schema.Register(new DccAttributeDescriptor("Wear",DccAttributeScope.Point,DccAttributeKind.Int,true)));
        }
    }

    [Fact,Trait("Category","Unit")]public void Inherit_PropagatesAcrossElements(){
        var Schema=CreateStandardSchema();
        var Table=new DccAttributeTable(Schema);
        var Source=DccElementId.FromName("Door","Face0");
        var Target=DccElementId.FromName("Door","Point0");
        Table.Set(Source,"Wear",0.75f);
        Table.Set(Source,"PhysicsMaterial","Iron");
        Table.Set(Source,"AuthorNote","scratch near handle");
        {
            //指定した属性だけを継承すると他は移らない
            Table.Inherit(Source,Target,["PhysicsMaterial","Wear"]);
            Assert.Equal("Iron",Table.Get<string>(Target,"PhysicsMaterial"));
            Assert.Equal(0.75f,Table.Get<float>(Target,"Wear"),5);
            Assert.False(Table.Has(Target,"AuthorNote"));
        }
    }

    [Fact,Trait("Category","Unit")]public void StripUnusedForRuntime_RemovesEditorOnlyAndUnreferenced(){
        var Schema=CreateStandardSchema();
        var Table=new DccAttributeTable(Schema);
        var Element=DccElementId.FromName("Door","Face0");
        Table.Set(Element,"Wear",0.5f);
        Table.Set(Element,"PhysicsMaterial","Wood");
        Table.Set(Element,"AuthorNote","internal comment");
        Table.Set(Element,"Velocity",100);
        {
            //必要な実行時属性だけを残し、制作専用と未使用を確実に落とす
            var Required=new HashSet<string>(StringComparer.Ordinal){"PhysicsMaterial","AuthorNote"};
            var Stripped=Table.StripUnusedForRuntime(Required);
            Assert.True(Stripped.Has(Element,"PhysicsMaterial"));
            Assert.Equal("Wood",Stripped.Get<string>(Element,"PhysicsMaterial"));
            Assert.False(Stripped.Has(Element,"AuthorNote"));
            Assert.False(Stripped.Has(Element,"Wear"));
            Assert.False(Stripped.Has(Element,"Velocity"));
            Assert.Single(Stripped.GetAttributeNames(Element));
        }
    }
}
