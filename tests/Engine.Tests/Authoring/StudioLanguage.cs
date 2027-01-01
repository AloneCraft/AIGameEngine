using Xunit;
using Target=AIGameEngine.Authoring.StudioLanguage;

namespace AIGameEngine.Authoring.Tests;

public sealed class StudioLanguage{
    [Fact,Trait("Category","Unit")]public void Of(){
        {
            //知っている名前
            Assert.Equal("Español",Target.Of("es").OwnName);
        }
        {
            //未設定と知らない名前は日本語
            Assert.Equal("ja",Target.Of(null).Code);
            Assert.Equal("ja",Target.Of("xx").Code);
        }
    }

    [Fact,Trait("Category","Unit")]public void NameIn(){
        var Japanese=Target.Of("ja");
        Assert.Equal(["日本語","英語","スペイン語","中国語","韓国語"],Target.All.Select(Item=>Item.NameIn(Japanese)));
        Assert.Equal("Spanish",Target.Of("es").NameIn(Target.Of("en")));
        Assert.All(Target.All,Item=>Assert.Equal(Target.All.Count,Item.Names.Count));
    }
}
