namespace CSharpGameEngine.Ui;
/// <summary>sRGB の色。0～255。</summary>
public readonly record struct UiColor(byte R,byte G,byte B,byte A=255) {
    /// <summary><c>#RRGGBB</c> か <c>#RRGGBBAA</c>。</summary>
    public static UiColor Parse(string Text){
        ArgumentNullException.ThrowIfNull(Text);
        if(Text.Length is not (7 or 9)||Text[0]!='#'){ throw new FormatException($"'{Text}' is not #RRGGBB or #RRGGBBAA."); }
        return new(Convert.ToByte(Text.Substring(1,2),16),Convert.ToByte(Text.Substring(3,2),16),Convert.ToByte(Text.Substring(5,2),16),
            Text.Length==9?Convert.ToByte(Text.Substring(7,2),16):(byte)255);
    }
    public override string ToString()=>this.A==255?$"#{this.R:X2}{this.G:X2}{this.B:X2}":$"#{this.R:X2}{this.G:X2}{this.B:X2}{this.A:X2}";
}
