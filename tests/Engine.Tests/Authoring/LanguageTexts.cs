using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using Target=AIGameEngine.Authoring.ComponentCatalog;

namespace AIGameEngine.Authoring.Tests;

public sealed class LanguageTexts{
    private const string Source="""
        namespace Game;
        /// <name xml:lang="ja">車</name>
        /// <name xml:lang="es">Vehículo</name>
        /// <summary>車輪で走る車。</summary>
        /// <summary xml:lang="en">A car that drives on wheels.</summary>
        public struct Vehicle{
            /// <name xml:lang="ja">持ち上げる高さ</name>
            /// <summary xml:lang="ja">リセットで持ち上げる高さ。</summary>
            /// <summary xml:lang="en">Height to lift on reset.</summary>
            public float ResetLift;
            public float Plain;
        }
        """;

    // ゲームのビルドと同じく、XML 文書を出力しない設定（None）と、出力する設定（Diagnose）の両方で読めること。
    [Theory,Trait("Category","Unit")]
    [InlineData(DocumentationMode.None)]
    [InlineData(DocumentationMode.Diagnose)]
    public void Build(DocumentationMode Mode){
        var Tree=CSharpSyntaxTree.ParseText(Source,new CSharpParseOptions(documentationMode:Mode));
        var Compilation=CSharpCompilation.Create("Game",[Tree],[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var Catalog=Target.Parse(AIGameEngine.SceneAnalysis.Json.SceneJsonSchemaBuilder.Build(Compilation));
        var Vehicle=Catalog.Component("Game.Vehicle")!;
        {
            //部品の名前と説明。指定のない説明は日本語
            Assert.Equal("車",Vehicle.NameIn("ja"));
            Assert.Equal("Vehículo",Vehicle.NameIn("es"));
            Assert.Equal("車輪で走る車。",Vehicle.SummaryIn("ja"));
            Assert.Equal("A car that drives on wheels.",Vehicle.SummaryIn("en"));
        }
        {
            //その言語の名前がなければ API 名、説明がなければ英語、次に日本語
            Assert.Equal("Vehicle",Vehicle.NameIn("ko"));
            Assert.Equal("A car that drives on wheels.",Vehicle.SummaryIn("ko"));
        }
        {
            //値の名前と説明
            var Lift=Vehicle.Members[0];
            Assert.Equal("持ち上げる高さ",Lift.NameIn("ja"));
            Assert.Equal("ResetLift",Lift.NameIn("en"));
            Assert.Equal("リセットで持ち上げる高さ。",Lift.Summary);
            Assert.Equal("Height to lift on reset.",Lift.SummaryIn("en"));
        }
        {
            //コメントのない値
            var Plain=Vehicle.Members[1];
            Assert.Equal("Plain",Plain.NameIn("ja"));
            Assert.Null(Plain.SummaryIn("ja"));
        }
    }
}
