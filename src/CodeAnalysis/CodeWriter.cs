using System.Text;

namespace AIGameEngine.CodeAnalysis;

/// <summary>ソースジェネレーター出力のインデントおよびブロック開閉を管理する軽量ライタ。</summary>
internal sealed class CodeWriter {
    private readonly StringBuilder Buffer=new(4096);
    private int IndentLevel;

    internal void Line(string Text){
        if(Text.Length>0){
            this.Buffer.Append(' ',this.IndentLevel*4);
            this.Buffer.Append(Text);
        }
        this.Buffer.Append('\n');
    }

    internal void OpenBlock(string Header){
        this.Line(Header+" {");
        this.IndentLevel++;
    }

    internal void CloseBlock(string Suffix=""){
        if(this.IndentLevel>0){ this.IndentLevel--; }
        this.Line("}"+Suffix);
    }

    internal void Block(string Header,Action Body,string Suffix=""){
        this.OpenBlock(Header);
        Body();
        this.CloseBlock(Suffix);
    }

    public override string ToString()=>this.Buffer.ToString();
}
