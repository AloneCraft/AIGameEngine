using CSharpGameEngine.SceneSchema.Cli;

namespace AIGameEngine.Compiler;

/// <summary>シーンの JSON と画面の詳細の欄が使う、部品の型の一覧。普通のビルドの最後の工程と同じものを、メモリの中の dll から作る。</summary>
internal static class GameTypes {
    /// <summary>中身が変わったときだけ書く。書いたかどうかを返す。</summary>
    /// <param name="Current">書く直前に、作った版が今のファイルと同じかを調べる。違えば、捨てられる版なので書かない。</param>
    internal static bool Write(byte[] Assembly,string References,string SchemaPath,Func<bool> Current){
        if(!SceneSchemaExtractor.TryRead(new MemoryStream(Assembly,writable:false),out var Schema)){return false;}
        var Text=SceneSchemaDefaults.Add(Assembly,References,Schema);
        if(!Current()){throw new IOException("C# がもう変わっているので、部品の型の一覧は次の版で書きます。");}
        return SceneSchemaExtractor.WriteIfChanged(SchemaPath,Text);
    }
}
