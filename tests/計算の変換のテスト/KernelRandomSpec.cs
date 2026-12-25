using System.Globalization;
using System.Text;

namespace CSharpGameEngine.Kernels.Tests;

/// <summary>
/// 種を決めた乱数で C# の計算を作り、CPU と GPU の答えを比べる。整数だけを使うので、完全に一致する。
/// 落ちたときは、種と作った C# がそのまま出る。
/// </summary>
public sealed class KernelRandomSpec {
    private const int Programs=60;

    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void Answer(KernelLanguage Language){
        for(var Seed=0;Seed<Programs;Seed++){
            var Text=new Writer(Seed).Program();
            var Actual=Comparison.Run(new(Text),(Type,Index)=>{
                var Dice=new Random(Index*7919+1);
                var Row=Activator.CreateInstance(Type)!;
                foreach(var Name in "ABC"){ Comparison.Set(Row,Name.ToString(),Dice.Next(2)==0?Dice.Next(-9,9):Dice.Next(int.MinValue,int.MaxValue)); }
                return Comparison.Set(Row,"U",(uint)Dice.Next(int.MinValue,int.MaxValue));
            },128,Language,new(){ RemoveUnused=false },2);
            try{
                Actual.AssertSame();
            }catch(Exception Error){
                Assert.Fail($"種 {Seed}: {Error.Message}\n{Text}\n"+ShaderTools.Numbered(Actual.Program.Write(Actual.Program.Passes[0],Language)));
            }
        }
    }

    private sealed class Writer(int Seed) {
        private readonly Random Dice=new(Seed);
        private readonly StringBuilder Text=new();
        private int Loops;

        internal string Program(){
            this.Text.Append("""
                public struct Pack { public int X; public uint Y; public int Next(int Step){ this.X=this.X*31+Step; this.Y^=(uint)this.X>>3; return this.X; } public readonly int Peek(int Step)=>this.X-Step; }
                [Effect] public struct Fx {
                public struct Row { public int A,B,C; public uint U; public Pack P; }
                private static int Bump(ref int Value,int By){ Value+=By; return Value^By; }
                private static int Mix(int Left,uint Right){ Left-=(int)(Right>>5); return Left*5; }
                private static bool Flip(ref uint Value){ Value=~Value*3u; return (Value&1u)==0u; }

                """);
            for(var Stage=0;Stage<2;Stage++){
                this.Text.Append($"public static void Stage{Stage}(ref Row Row,uint Index){{ unchecked{{\nint x=Row.A,y=Row.B,z=Row.C; uint u=Row.U,v=Index; bool p=x>y,q=false; var k=Row.P;\n");
                this.Block(3,6);
                this.Text.Append("Row.A=x; Row.B=y; Row.C=z+(p?1:0)+(q?2:0); Row.U=u^v; Row.P=k;\n}}\n");
            }
            return this.Text.Append('}').ToString();
        }

        private T Pick<T>(params T[]Items)=>Items[this.Dice.Next(Items.Length)];
        private void Block(int Depth,int Count){
            for(var Index=0;Index<Count;Index++){ this.Statement(Depth); }
        }
        private void Statement(int Depth){
            switch(this.Dice.Next(Depth>0?10:7)){
                case 0:this.Text.Append($"{this.Pick("x","y","z","k.X")}={this.Int(3)};\n");break;
                case 1:this.Text.Append($"{this.Pick("u","v","k.Y")}={this.UInt(3)};\n");break;
                case 2:this.Text.Append($"{this.Pick("p","q")}={this.Bool(3)};\n");break;
                case 3:this.Text.Append($"{this.Pick("x","y","z","k.X")}{this.Pick("+=","-=","*=","^=","&=","|=","<<=",">>=",">>>=")}{this.Int(2)};\n");break;
                case 4:this.Text.Append($"{this.Pick("u","v")}{this.Pick("+=","-=","*=","^=","&=","|=")}{this.UInt(2)};\n");break;
                case 5:this.Text.Append(this.Pick("x++;\n","--y;\n","k.Next(z);\n","Bump(ref z,3);\n","u--;\n"));break;
                case 6:this.Text.Append($"var t{this.Loops}={this.Int(2)}; z^=t{this.Loops++};\n");break;
                case 7:
                case 8:
                    this.Text.Append($"if({this.Bool(2)}){{\n");
                    this.Block(Depth-1,2);
                    if(this.Dice.Next(2)==0){
                        this.Text.Append("}else{\n");
                        this.Block(Depth-1,2);
                    }
                    this.Text.Append("}\n");
                    break;
                default:
                    var Name="i"+this.Loops++;
                    this.Text.Append($"for(var {Name}=0;{Name}<{this.Dice.Next(1,6)};{Name}++){{\n");
                    this.Block(Depth-1,2);
                    if(this.Dice.Next(2)==0){ this.Text.Append($"if({this.Bool(1)}){{ {this.Pick("break","continue")}; }}\n"); }
                    this.Text.Append($"x+={Name};\n}}\n");
                    break;
            }
        }
        private string Int(int Depth){
            if(Depth==0){ return this.Pick("x","y","z","k.X",this.Dice.Next(-9,99).ToString(CultureInfo.InvariantCulture),"int.MinValue","0x55aa55aa"); }
            return this.Dice.Next(15) switch{
                0=>$"({this.Int(Depth-1)}+{this.Int(Depth-1)})",1=>$"{this.Int(Depth-1)}-({this.Int(Depth-1)})",2=>$"({this.Int(Depth-1)})*({this.Int(Depth-1)})",
                3=>$"(({this.Int(Depth-1)}&{this.Int(Depth-1)})|({this.Int(Depth-1)}))",4=>$"(({this.Int(Depth-1)}^{this.Int(Depth-1)})&{this.Int(0)})",
                5=>$"(({this.Int(Depth-1)}){this.Pick("<<",">>",">>>")}({this.Int(Depth-1)}))",6=>$"(({this.Int(Depth-1)}>>1){this.Pick("/","%")}(({this.Int(Depth-1)}&63|1)*{this.Pick("1","-1")}))",
                7=>$"~({this.Int(Depth-1)})",8=>$"-({this.Int(Depth-1)})",9=>$"({this.Bool(Depth-1)}?{this.Int(Depth-1)}:{this.Int(Depth-1)})",
                10=>$"(int)({this.UInt(Depth-1)})",11=>$"Bump(ref {this.Pick("x","y","z","k.X")},{this.Int(Depth-1)})",12=>$"Mix({this.Int(Depth-1)},{this.UInt(Depth-1)})",
                13=>$"k.{this.Pick("Next","Peek")}({this.Int(Depth-1)})",_=>$"Math.{this.Pick("Min","Max")}({this.Int(Depth-1)},{this.Int(Depth-1)})"
            };
        }
        private string UInt(int Depth){
            if(Depth==0){ return this.Pick("u","v","k.Y","7u","0xffffffffu","2654435769u"); }
            return this.Dice.Next(7) switch{
                0=>$"({this.UInt(Depth-1)}+{this.UInt(Depth-1)})",1=>$"({this.UInt(Depth-1)}*{this.UInt(Depth-1)})",2=>$"({this.UInt(Depth-1)}-{this.UInt(Depth-1)}^{this.UInt(Depth-1)})",
                3=>$"({this.UInt(Depth-1)}{this.Pick("<<",">>")}({this.Int(Depth-1)}))",4=>$"({this.UInt(Depth-1)}{this.Pick("/","%")}({this.UInt(Depth-1)}|1u))",
                5=>$"(uint)({this.Int(Depth-1)})",_=>$"({this.Bool(Depth-1)}?{this.UInt(Depth-1)}:{this.UInt(Depth-1)})"
            };
        }
        private string Bool(int Depth){
            if(Depth==0){ return this.Pick("p","q","x<y","u>v"); }
            return this.Dice.Next(8) switch{
                0=>$"({this.Int(Depth-1)}{this.Pick("<","<=",">",">=","==","!=")}{this.Int(Depth-1)})",1=>$"({this.UInt(Depth-1)}{this.Pick("<",">=")}{this.UInt(Depth-1)})",
                2=>$"({this.Bool(Depth-1)}&&{this.Bool(Depth-1)})",3=>$"({this.Bool(Depth-1)}||{this.Bool(Depth-1)})",4=>$"!({this.Bool(Depth-1)})",
                5=>$"({this.Bool(Depth-1)}{this.Pick("&","|","^")}{this.Bool(Depth-1)})",6=>$"Flip(ref {this.Pick("u","v")})",_=>this.Bool(0)
            };
        }
    }
}
