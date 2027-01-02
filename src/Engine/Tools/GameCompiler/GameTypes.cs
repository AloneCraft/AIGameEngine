using AIGameEngine.SceneSchema.Cli;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Compiler;

/// <summary>シーンの JSON と画面の詳細の欄が使う、部品の型の一覧。普通のビルドの最後の工程と同じものを、メモリの中の dll から作る。</summary>
internal static class GameTypes{
    /// <summary>中身が変わったときだけ書く。書いたかどうかを返す。</summary>
    /// <param name="Current">書く直前に、作った版が今のファイルと同じかを調べる。違えば、捨てられる版なので書かない。</param>
    internal static bool Write(byte[] Assembly,string References,string SchemaPath,Func<bool> Current){
        if(!SceneSchemaExtractor.TryRead(new MemoryStream(Assembly,writable:false),out var Schema)){return false;}
        var Text=SceneSchemaDefaults.Add(Assembly,References,Schema);
        if(!Current()){throw new IOException(T("C# がもう変わっているので、部品の型の一覧は次の版で書きます。","The C# has already changed, so the component type list will be written for the next version.","El C# ya ha cambiado, así que la lista de tipos de componente se escribirá en la próxima versión.","C# 已经变化，组件类型列表将在下一版本写出。","C#이 이미 바뀌었으므로 컴포넌트 형식 목록은 다음 버전에서 씁니다."));}
        return SceneSchemaExtractor.WriteIfChanged(SchemaPath,Text);
    }
}
