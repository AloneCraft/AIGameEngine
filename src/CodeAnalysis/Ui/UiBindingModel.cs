using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
namespace CSharpGameEngine.CodeAnalysis;
/// <summary>読むか渡す項目 1 つ。</summary>
internal readonly struct UiBoundMember(string Name,string Type,UiValueShape Shape) {
    internal readonly string Name=Name;
    internal readonly string Type=Type;
    internal readonly UiValueShape Shape=Shape;
}
/// <summary>画面ファイルに書いてある、コンポーネントの型 1 つ。画面で扱える項目は、書いていない物も全部持つ。</summary>
internal readonly struct UiBoundComponent(string Name,string Type,ImmutableArray<UiBoundMember>Members) {
    internal readonly string Name=Name;
    internal readonly string Type=Type;
    internal readonly ImmutableArray<UiBoundMember>Members=Members;
}
/// <summary>画面ファイルに書いてあるイベント 1 つ。</summary>
internal readonly struct UiBoundEvent(string Name,string Type,ImmutableArray<UiBoundMember>Arguments,ImmutableArray<UiBoundMember>Settable,ImmutableArray<(string Member,string Argument)>Repeated,Location Written) {
    internal readonly string Name=Name;
    internal readonly string Type=Type;
    /// <summary>コンストラクターへ渡す項目。</summary>
    internal readonly ImmutableArray<UiBoundMember>Arguments=Arguments;
    /// <summary>作った後で書く項目。</summary>
    internal readonly ImmutableArray<UiBoundMember>Settable=Settable;
    /// <summary>コンストラクターへ渡しても、C# の決まりで後からも書かなければならない <c>required</c> の項目と、同じ値の引数。</summary>
    internal readonly ImmutableArray<(string Member,string Argument)>Repeated=Repeated;
    /// <summary>最初に書いてある場所。</summary>
    internal readonly Location Written=Written;
}
/// <summary>画面ファイルを全部読んだ結果。</summary>
internal readonly struct UiBindingModel(ImmutableArray<UiBoundComponent>Components,ImmutableArray<UiBoundEvent>Events,ImmutableArray<Diagnostic>Diagnostics,bool IsDrawn) {
    internal static readonly UiBindingModel Empty=new([],[],[],false);
    internal readonly ImmutableArray<UiBoundComponent>Components=Components;
    internal readonly ImmutableArray<UiBoundEvent>Events=Events;
    internal readonly ImmutableArray<Diagnostic>Diagnostics=Diagnostics;
    /// <summary>画面を描く System がある環境か。</summary>
    internal readonly bool IsDrawn=IsDrawn;
}
