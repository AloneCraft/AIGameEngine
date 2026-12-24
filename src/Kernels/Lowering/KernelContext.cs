using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.Kernels;

/// <summary>翻訳 1 回の間に共有する表。型、格子、関数を、C# の記号から 1 度だけ作る。</summary>
internal sealed class KernelContext(Compilation Compilation,CancellationToken Token) {
    private const string EffectsNamespace="CSharpGameEngine.Effects";
    private readonly Dictionary<ISymbol,KernelType?>Structs=new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol,KernelGrid?>GridsByCell=new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol,KernelFunction>Functions=new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol>Unfinished=new(SymbolEqualityComparer.Default);
    private int Names;
    private int CellWords;

    internal Compilation Compilation { get; }=Compilation;
    internal CancellationToken Token { get; }=Token;
    internal KernelProblems Problems { get; }=new();
    /// <summary>使う struct。中に入る物から並ぶ。</summary>
    internal List<KernelType>StructTypes { get; }=[];
    internal List<KernelGrid>Grids { get; }=[];
    /// <summary>効果が持つ立体の格子。なければ null。</summary>
    internal KernelVolume?Volume { get; private set; }

    /// <summary>
    /// 書き出す名前。どの言語の予約語とも、ほかの名前とも重ならないように、最後に番号を付ける。
    /// 英数字でない文字は落とす。GLSL は下線の連続を禁じるので、下線も落とす。
    /// </summary>
    internal string NameOf(string Source){
        var Letters=string.Concat(Source.Where(static Letter=>Letter is >='a' and <='z' or >='A' and <='Z' or >='0' and <='9'));
        // GLSL は、gl_ で始まる名前も自分用に取ってある。
        if(Letters.Length==0||char.IsDigit(Letters[0])||Letters=="gl"){ Letters="v"+Letters; }
        return Letters+"_"+this.Names++;
    }

    /// <summary>GPU で使えない型なら null。エラーは出さない。</summary>
    internal KernelType?TypeOf(ITypeSymbol?Symbol){
        switch(Symbol?.SpecialType){
            case null:return null;
            case SpecialType.System_Void:return KernelType.Void;
            case SpecialType.System_Boolean:return KernelType.Bool;
            case SpecialType.System_Int32:return KernelType.Int;
            case SpecialType.System_UInt32:return KernelType.UInt;
            case SpecialType.System_Single:return KernelType.Float;
        }
        if(Symbol is not INamedTypeSymbol { IsValueType:true } Named){ return null; }
        if(Named.TypeKind==TypeKind.Enum){ return this.TypeOf(Named.EnumUnderlyingType); }
        switch(Named.ToDisplayString()){
            case "System.Numerics.Vector2":return KernelType.Vector2;
            case "System.Numerics.Vector3":return KernelType.Vector3;
            case "System.Numerics.Vector4":return KernelType.Vector4;
            case "CSharpGameEngine.Effects.OverLife":return KernelType.Curve;
            case "CSharpGameEngine.Effects.OverLife3":return KernelType.Curve3;
            case "CSharpGameEngine.Effects.EffectTable":return KernelType.Table;
        }
        if(!this.Structs.TryGetValue(Named,out var Found)){
            Found=this.CreateStruct(Named);
            this.Structs[Named]=Found;
        }
        return Found;
    }

    /// <summary>使えない型なら、エラーを出して null を返す。</summary>
    internal KernelType?RequireType(ITypeSymbol?Symbol,Location Location){
        var Type=this.TypeOf(Symbol);
        if(Type==null){ this.Problems.Report(KernelDiagnostics.UnsupportedType,Location,Symbol?.ToDisplayString()??"?"); }
        return Type;
    }

    private KernelType?CreateStruct(INamedTypeSymbol Symbol){
        // 効果、出来事、EffectFrame は CPU のための値も持つ。GPU に送れない値は、使ったときだけエラーにする。
        var IsPartial=IsEvent(Symbol)||IsEffectType(Symbol,"EffectFrame")||Symbol.GetAttributes().Any(static Item=>IsEffectType(Item.AttributeClass,"EffectAttribute"));
        if(Symbol.TypeKind!=TypeKind.Struct||Symbol.IsGenericType||Symbol.IsRefLikeType||Symbol.DeclaringSyntaxReferences.IsEmpty){ return null; }
        // 重なった置き方では、書いた値を別の型で読める。GPU の値は重ねられない。
        if(Symbol.GetAttributes().Any(static Item=>Item.AttributeClass?.ToDisplayString()=="System.Runtime.InteropServices.StructLayoutAttribute"&&Item.ConstructorArguments.FirstOrDefault().Value is (int)LayoutKind.Explicit)){ return null; }
        var Members=ImmutableArray.CreateBuilder<KernelMember>();
        foreach(var Field in Symbol.GetMembers().OfType<IFieldSymbol>().Where(static Field=>!Field.IsStatic)){
            var Type=this.TypeOf(Field.Type);
            if(Type==null&&IsPartial){
                // 世界の場所は、固定点からの差にして送る。固定点そのものは送らない。
                if(!IsPlace(Field.Type)||IsEffectType(Symbol,"EffectFrame")){ continue; }
                Type=KernelType.Vector3;
            }
            if(Type==null||Field.RefKind!=RefKind.None||Field.IsFixedSizeBuffer){ return null; }
            var Name=Field.Name;
            if(Field.AssociatedSymbol is { } Owner){ Name=Owner.Name; }
            Members.Add(new(this.NameOf(Name),Name,Type));
        }
        // 値のない struct は WGSL で書けない。
        if(Members.Count==0){ return null; }
        var Result=new KernelType(KernelKind.Struct,this.NameOf(Symbol.Name),Symbol.ToDisplayString(),Members.ToImmutable());
        this.StructTypes.Add(Result);
        return Result;
    }

    internal static bool IsEffectType(ITypeSymbol?Symbol,string Name)=>Symbol is INamedTypeSymbol Named&&Named.Name==Name&&Named.ContainingNamespace?.ToDisplayString()==EffectsNamespace;
    /// <summary>寿命の間に変わる値か。</summary>
    internal static bool IsCurve(ITypeSymbol?Symbol)=>IsEffectType(Symbol,"OverLife")||IsEffectType(Symbol,"OverLife3");
    /// <summary>場面から集めた値（風、近くの形など）か。</summary>
    internal static bool IsSource(ITypeSymbol Symbol)=>Symbol.AllInterfaces.Any(static Item=>IsEffectType(Item,"IEffectSource"));
    internal static bool IsWords(ITypeSymbol?Symbol)=>IsEffectType(Symbol,"EffectWords");
    internal static bool IsEvent(ITypeSymbol Symbol)=>Symbol.AllInterfaces.Any(static Item=>Item.ToDisplayString()=="CSharpGameEngine.Entities.IEvent");
    /// <summary>世界の場所（<c>Logical.Vector3</c>）か。名前空間は、ゲームが選んだ精度ごとに違う。</summary>
    internal static bool IsPlace(ITypeSymbol?Symbol)=>Symbol is INamedTypeSymbol { Name:"Vector3",ContainingNamespace.Name:"Logical64" or "Logical128" or "Logical192" or "LogicalFloat" or "LogicalDouble" };
    internal static bool IsGrid(ITypeSymbol?Symbol)=>IsEffectType(Symbol,"EffectGrid");

    /// <summary>使えない目なら、エラーを出して null を返す。</summary>
    internal KernelGrid?RequireGrid(ITypeSymbol Symbol,Location Location){
        var Cell=((INamedTypeSymbol)Symbol).TypeArguments[0];
        if(!this.GridsByCell.TryGetValue(Cell,out var Grid)){
            Grid=this.CreateGrid(Cell);
            this.GridsByCell[Cell]=Grid;
        }
        if(Grid==null){ this.Problems.Report(KernelDiagnostics.GridUse,Location,Symbol.ToDisplayString(),"the cell must be a struct of int and uint values with [EffectCells(count)]"); }
        return Grid;
    }
    private KernelGrid?CreateGrid(ITypeSymbol Cell){
        var Attribute=Cell.GetAttributes().FirstOrDefault(static Item=>IsEffectType(Item.AttributeClass,"EffectCellsAttribute"));
        if(Attribute?.ConstructorArguments.FirstOrDefault().Value is not int Count||Count<=0||this.TypeOf(Cell) is not { } Type||!IsWhole(Type)){ return null; }
        var Grid=new KernelGrid(this.Grids.Count,Type,Count,this.CellWords);
        this.CellWords+=Count*Type.Words;
        this.Grids.Add(Grid);
        return Grid;
    }
    internal static bool IsVolume(ITypeSymbol?Symbol)=>IsEffectType(Symbol,"EffectVolume");
    /// <summary>立体の格子の目の型に付いた印。</summary>
    internal static AttributeData?VolumeOf(ITypeSymbol?Cell)=>Cell?.GetAttributes().FirstOrDefault(static Item=>IsEffectType(Item.AttributeClass,"EffectVolumeAttribute"));
    /// <summary>使えない目なら、エラーを出して null を返す。</summary>
    internal KernelVolume?RequireVolume(ITypeSymbol Cell,Location Location){
        var Attribute=VolumeOf(Cell);
        object?Named(string Name)=>Attribute?.NamedArguments.FirstOrDefault(Item=>Item.Key==Name).Value.Value;
        KernelVolume?Fail(string Reason){
            this.Problems.Report(KernelDiagnostics.GridUse,Location,Cell.Name,Reason);
            return null;
        }
        if(Attribute==null){ return Fail("a cell of an EffectVolume needs [EffectVolume(Size=…,Resolution=…)]"); }
        if(this.TypeOf(Cell) is not { Kind:KernelKind.Struct } Type||!Type.Members.All(static Member=>Member.Type.Kind is KernelKind.Float or KernelKind.Vector||KernelVolume.IsSum(Member))||Type.HasCurve||Type.HasTable){
            return Fail("a cell can hold only float, Vector2, Vector3, Vector4, int and uint values");
        }
        if(this.Volume is { } Known){
            if(Known.Cell==Type){ return Known; }
            return Fail("an effect can have one EffectVolume");
        }
        var Cells=Named("Cells") as int? ??500_000;
        var Boxes=Named("Boxes") as int? ??1;
        // 値の置き場を入れ替えるときは 2 倍になる。
        if(Cells is <64 or >MostCells||Boxes<1||(long)Cells*Boxes*Type.Words*2>MostVolumeWords){ return Fail($"Cells must be 64 to {MostCells}, Boxes 1 or more, and all boxes together can hold up to {MostVolumeWords/2} values"); }
        if(Named("Size") is not string Size||Named("Resolution") is not string Resolution){ return Fail("set Size and Resolution in [EffectVolume] to the names of a Vector3 and an int of the effect"); }
        return this.Volume=new(Type,Cells,Boxes,Size,Resolution);
    }
    /// <summary>1 度の呼び出しで動かせる、組の数の上限（65,535）に合わせた、目の数の上限。</summary>
    private const int MostCells=4_000_000;
    /// <summary>箱の置き場の、語の上限（256 MB）。1 度の呼び出しで、箱 1 つを 0 に戻せる大きさでもある。</summary>
    private const long MostVolumeWords=1L<<26;
    private static bool IsWhole(KernelType Type)=>Type.Kind is KernelKind.Int or KernelKind.UInt||Type.Kind==KernelKind.Struct&&Type.Members.All(static Member=>IsWhole(Member.Type));

    /// <summary>
    /// ソースのあるメソッドを関数にする。翻訳できないときは、理由を報告して null を返す。
    /// 呼ぶ先を先に作り終えるので、関数は使う順に並ぶ。
    /// </summary>
    internal KernelFunction?RequireFunction(IMethodSymbol Method,Location Location){
        if(this.Functions.TryGetValue(Method,out var Known)){
            if(this.Unfinished.Contains(Method)){
                this.Problems.Report(KernelDiagnostics.Recursion,Location,Method.Name);
                return null;
            }
            if(Known.IsBroken){ return null; }
            return Known;
        }
        this.Token.ThrowIfCancellationRequested();
        var Callable=!Method.IsGenericMethod&&!Method.IsAsync&&!Method.IsExtern&&!Method.ContainingType.IsGenericType&&!Method.ReturnsByRef&&!Method.ReturnsByRefReadonly
            &&Method.ContainingType.TypeKind is TypeKind.Struct or TypeKind.Class&&(Method.IsStatic||Method.ContainingType.IsValueType)&&!Method.DeclaringSyntaxReferences.IsEmpty;
        if(!Callable){
            this.Problems.Report(KernelDiagnostics.UnsupportedCall,Location,Method.ToDisplayString());
            return null;
        }
        var ReturnType=Method.ReturnType;
        var Name=Method.Name;
        if(Method.MethodKind==MethodKind.Constructor){
            ReturnType=Method.ContainingType;
            Name=ReturnType.Name;
        }
        var Function=new KernelFunction(this.NameOf(Name),this.RequireType(ReturnType,Method.Locations[0])??KernelType.Void);
        this.Functions[Method]=Function;
        this.Unfinished.Add(Method);
        var Before=this.Problems.Items.Count;
        new MethodLowering(this,Method,Function).Lower();
        this.Unfinished.Remove(Method);
        Function.IsBroken=this.Problems.Items.Count>Before;
        if(Function.IsBroken){ return null; }
        return Function;
    }
}
