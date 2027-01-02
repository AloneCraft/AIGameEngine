using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Contracts;
using Xunit;

namespace AIGameEngine.Authoring.Tests;

[CollectionDefinition("UiText",DisableParallelization=true)]
public sealed class UiTextCollection;

[Collection("UiText")]
public class TranslatedNameSpec{
    private const string Schema="""
        {"definitions":{
            "component":{"properties":{"type":{"enum":["Game.Mover"]}}},
            "type:Game.Mover":{"type":"object","x-names":{"ja":"移動","en":"Mover"},"properties":{
                "Speed":{"type":"number","x-summary":"進む速さ。","x-names":{"ja":"速さ","en":"Speed"},"x-summaries":{"en":"How fast it moves.","ko":"빠르기."}},
                "Plain":{"type":"number"}}}}}
        """;

    [Fact,Trait("Category","Unit")]public void Component(){
        var Before=(UiText.Current,UiText.ApiNames);
        try{
            var Type=AIGameEngine.Authoring.ComponentCatalog.Parse(Schema).Component("Game.Mover")!;
            var Speed=Type.Members[0];
            {
                //日本語は、日本語の名前と、言語を指定していない説明
                UiText.Current=UiLanguage.Japanese;
                UiText.ApiNames=false;
                Assert.Equal("移動",Type.Label);
                Assert.Equal("速さ",Speed.Label);
                Assert.Equal("進む速さ。",Speed.Description);
            }
            {
                //その言語の訳があれば使い、なければ英語
                UiText.Current=UiLanguage.Korean;
                Assert.Equal("Speed",Speed.Label);
                Assert.Equal("빠르기.",Speed.Description);
                UiText.Current=UiLanguage.Spanish;
                Assert.Equal("How fast it moves.",Speed.Description);
            }
            {
                //API の名前で出すとき
                UiText.Current=UiLanguage.Japanese;
                UiText.ApiNames=true;
                Assert.Equal("Mover",Type.Label);
                Assert.Equal("Speed",Speed.Label);
            }
            {
                //訳のない値は API の名前
                UiText.ApiNames=false;
                Assert.Equal("Plain",Type.Members[1].Label);
                Assert.Null(Type.Members[1].Description);
            }
        }finally{
            (UiText.Current,UiText.ApiNames)=Before;
        }
    }

    [Fact,Trait("Category","Unit")]public void EngineComponent(){
        var Before=(UiText.Current,UiText.ApiNames);
        try{
            //エンジンの型は型の一覧に訳がないので、エンジンの説明コメントから引く
            const string Engine="""
                {"definitions":{
                    "component":{"properties":{"type":{"enum":["AIGameEngine.Runtime.Lighting.DirectionalLight"]}}},
                    "type:AIGameEngine.Runtime.Lighting.DirectionalLight":{"type":"object","properties":{"Color":{"type":"string"}}}}}
                """;
            UiText.Current=UiLanguage.Japanese;
            UiText.ApiNames=false;
            var Type=AIGameEngine.Authoring.ComponentCatalog.Parse(Engine).Component("AIGameEngine.Runtime.Lighting.DirectionalLight")!;
            Assert.Equal("平行光",Type.Label);
            Assert.Equal("色",Type.Members[0].Label);
        }finally{
            (UiText.Current,UiText.ApiNames)=Before;
        }
    }

    [Fact,Trait("Category","Unit")]public void Choice(){
        var Before=(UiText.Current,UiText.ApiNames);
        try{
            //選択肢は、型の一覧の訳か、エンジンの説明コメントから引く
            const string Engine="""
                {"definitions":{
                    "component":{"properties":{"type":{"enum":["Game.Part"]}}},
                    "type:Game.Part":{"type":"object","properties":{
                        "Mode":{"enum":["Steady"],"x-type":"LampMode","x-enum-names":{"Steady":{"ja":"点灯"}}},
                        "Shape":{"enum":["Box"],"x-type":"ColliderShape","x-full-type":"AIGameEngine.Runtime.Physics.ColliderShape"}}}}}
                """;
            UiText.Current=UiLanguage.Japanese;
            UiText.ApiNames=false;
            var Type=AIGameEngine.Authoring.ComponentCatalog.Parse(Engine).Component("Game.Part")!;
            Assert.Equal("点灯",Type.Members[0].Type.LabelOf("Steady"));
            Assert.NotEqual("Box",Type.Members[1].Type.LabelOf("Box"));
            UiText.ApiNames=true;
            Assert.Equal("Box",Type.Members[1].Type.LabelOf("Box"));
        }finally{
            (UiText.Current,UiText.ApiNames)=Before;
        }
    }

    [Fact,Trait("Category","Unit")]public void DisplayTitle(){
        var Before=(UiText.Current,UiText.ApiNames);
        try{
            var Noise=new DccShaderNode{Id="a",Title="ノイズ",Kind=DccShaderNodeKind.SimplexNoise};
            var Named=new DccShaderNode{Id="b",Title="マグマノイズ",Kind=DccShaderNodeKind.SimplexNoise};
            {
                //初めの名前は今の言語、付け直した名前はそのまま
                UiText.Current=UiLanguage.English;
                UiText.ApiNames=false;
                Assert.Equal("Noise",DccShaderGraphRecipe.DisplayTitle(Noise));
                Assert.Equal("マグマノイズ",DccShaderGraphRecipe.DisplayTitle(Named));
                Assert.Equal("ノイズ",Noise.Title);
            }
            {
                //API の名前で出すとき
                UiText.ApiNames=true;
                Assert.Equal("SimplexNoise",DccShaderGraphRecipe.DisplayTitle(Noise));
            }
        }finally{
            (UiText.Current,UiText.ApiNames)=Before;
        }
    }
}
