using Microsoft.CodeAnalysis;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.CodeAnalysis;
/// <summary>画面と C# の間で受け渡しできる値の種類。</summary>
internal enum UiValueShape:byte{
    /// <summary>画面では扱えない型。</summary>
    None,
    Whole,Single,Logical,Flag,Words,Entity,
}
/// <summary>C# の型と、画面の値の対応。</summary>
internal static class UiValueShapes{
    private const string Logical="AIGameEngine.Numerics.LogicalScalar";
    private const string Entity="AIGameEngine.Entities.Entity";
    internal static UiValueShape Of(ITypeSymbol Type)=>Type.SpecialType switch{
        SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16
            or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64=>UiValueShape.Whole,
        SpecialType.System_Single=>UiValueShape.Single,
        SpecialType.System_Boolean=>UiValueShape.Flag,
        SpecialType.System_String=>UiValueShape.Words,
        _=>Type.ToDisplayString() switch{
            Logical=>UiValueShape.Logical,
            Entity=>UiValueShape.Entity,
            _=>UiValueShape.None,
        },
    };
    internal static bool IsNumber(UiValueShape Shape)=>Shape is UiValueShape.Whole or UiValueShape.Single or UiValueShape.Logical;
    /// <summary>読んだ値を、その型へ渡せるか。整数に、小数は渡せない。</summary>
    internal static bool CanPass(UiValueShape From,UiValueShape To)=>From==To||(To is UiValueShape.Single or UiValueShape.Logical&&IsNumber(From));
    /// <summary>コンポーネントの項目を読む式。</summary>
    internal static string Read(UiValueShape Shape,string Value)=>Shape switch{
        UiValueShape.Whole=>$"global::AIGameEngine.Ui.UiValue.Whole({Value})",
        UiValueShape.Single=>$"global::AIGameEngine.Ui.UiValue.Fraction({Value})",
        UiValueShape.Logical=>$"UiNumbers.Of({Value})",
        UiValueShape.Flag=>$"global::AIGameEngine.Ui.UiValue.Flag({Value})",
        UiValueShape.Words=>$"global::AIGameEngine.Ui.UiValue.Words({Value})",
        _=>$"global::AIGameEngine.Ui.UiValue.Of(UiScreenValues.RowOf({Value}))",
    };
    /// <summary>知らせの項目を C# の変数へ取り出す式。合わなければ false になる。</summary>
    internal static string Take(UiValueShape Shape,string Type,string Item,string Variable)=>Shape switch{
        UiValueShape.Whole=>$"Event.TryWhole<{Type}>({Item}, out var {Variable})",
        UiValueShape.Single=>$"Event.TryNumber({Item}, out var {Variable})",
        UiValueShape.Logical=>$"UiNumbers.TryLogical(Event, {Item}, out var {Variable})",
        UiValueShape.Flag=>$"Event.TryFlag({Item}, out var {Variable})",
        UiValueShape.Words=>$"Event.TryWords({Item}, out var {Variable})",
        _=>$"Event.TryRow({Item}, out var {Variable})",
    };
    internal static string Pass(UiValueShape Shape,string Variable){
        if(Shape==UiValueShape.Entity){return $"UiScreenValues.EntityOf({Variable})";}
        return Variable;
    }
    internal static string NameOf(UiValueShape Shape)=>Shape switch{
        UiValueShape.Whole=>T("整数","integer","entero","整数","정수"),
        UiValueShape.Single or UiValueShape.Logical=>T("数","number","número","数值","숫자"),
        UiValueShape.Flag=>T("true か false","true or false","true o false","true 或 false","true 또는 false"),
        UiValueShape.Words=>T("字","text","texto","文字","글자"),
        UiValueShape.Entity=>"Entity",
        _=>T("画面で扱えない型","type the UI cannot handle","tipo que la pantalla no admite","界面无法处理的类型","화면에서 다룰 수 없는 형식"),
    };
    /// <summary>ファイルに書いた整数が、その型に収まるか。</summary>
    internal static bool Holds(SpecialType Type,string Written){
        (long Least,ulong Most)=Type switch{
            SpecialType.System_SByte=>((long)sbyte.MinValue,(ulong)sbyte.MaxValue),
            SpecialType.System_Byte=>(0L,(ulong)byte.MaxValue),
            SpecialType.System_Int16=>((long)short.MinValue,(ulong)short.MaxValue),
            SpecialType.System_UInt16=>(0L,(ulong)ushort.MaxValue),
            SpecialType.System_Int32=>((long)int.MinValue,(ulong)int.MaxValue),
            SpecialType.System_UInt32=>(0L,(ulong)uint.MaxValue),
            SpecialType.System_Int64=>(long.MinValue,(ulong)long.MaxValue),
            _=>(0L,ulong.MaxValue),
        };
        var Culture=System.Globalization.CultureInfo.InvariantCulture;
        if(ulong.TryParse(Written,System.Globalization.NumberStyles.None,Culture,out var Positive)){return Positive<=Most;}
        return long.TryParse(Written,System.Globalization.NumberStyles.AllowLeadingSign,Culture,out var Signed)&&Signed>=Least&&Signed<=0;
    }
}
