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

    [Fact,Trait("Category","Unit")]public void Pick(){
        {
            //5 言語を並べた文
            Assert.Equal("保存",Target.Of("ja").Pick("保存¦Save¦Guardar¦保存¦저장"));
            Assert.Equal("저장",Target.Of("ko").Pick("保存¦Save¦Guardar¦保存¦저장"));
        }
        {
            //区切りのない文と、数がそろわない文はそのまま
            Assert.Equal("a|b",Target.Of("en").Pick("a|b"));
            Assert.Equal("保存¦Save",Target.Of("en").Pick("保存¦Save"));
        }
    }

    [Fact,Trait("Category","Unit")]public void NameIn(){
        var Japanese=Target.Of("ja");
        Assert.Equal(["日本語","英語","スペイン語","中国語","韓国語"],Target.All.Select(Item=>Item.NameIn(Japanese)));
        Assert.Equal("Spanish",Target.Of("es").NameIn(Target.Of("en")));
        Assert.All(Target.All,Item=>Assert.Equal(Target.All.Count,Item.Names.Count));
    }
}
