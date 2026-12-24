using CSharpGameEngine.SceneSchema.Cli;

namespace AIGameEngine.Compiler;

/// <summary>シーンの JSON と画面の詳細の欄が使う、部品の型の一覧。普通のビルドの最後の工程と同じものを、メモリの中の dll から作る。</summary>
internal static class GameTypes {
    /// <summary>中身が変わったときだけ書く。書いたかどうかを返す。</summary>
    internal static bool Write(byte[] Assembly,string References,string SchemaPath)=>
        References.Length>0&&SceneSchemaExtractor.TryRead(new MemoryStream(Assembly,writable:false),out var Schema)
        &&SceneSchemaExtractor.WriteIfChanged(SchemaPath,SceneSchemaDefaults.Add(Assembly,References,Schema));
}
