using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

/// <summary>
/// 数値の欄の文字を読む。計算式と全角を受け付け、普通の数は入力した桁のまま JSON の数にする。
/// </summary>
public static class NumberInput {
    /// <summary>全角の数字と記号を半角にし、日本語入力で入りやすい記号をそろえる。</summary>
    public static string Normalize(string Text){
        var Result=new StringBuilder();
        foreach(var Letter in Text.Normalize(NormalizationForm.FormKC)){
            Result.Append(Letter switch{
                'ー' or '−' or '‐' or '–' or '—'=>'-',
                '。' or '、'=>'.',
                '×'=>'*',
                '÷'=>'/',
                _=>Letter,
            });
        }
        return Result.ToString().Trim();
    }

    /// <summary>
    /// 数か計算式を JSON の数の文字にする。先頭が <c>*</c> か <c>/</c> なら、<paramref name="From"/> にかける・割る。
    /// 読めなければ false。
    /// </summary>
    public static bool TryRead(string Text,string? From,bool Whole,out string Number){
        Number="";
        Text=Normalize(Text);
        if(Text.Length==0){return false;}
        if(!Whole&&IsJsonNumber(Text)){
            Number=Text;
            return true;
        }
        if(Text[0] is '*' or '/'){
            if(From==null){return false;}
            Text="("+From+")"+Text;
        }
        try{
            var Reader=new Expression(Text);
            var Value=Reader.Sum();
            if(!Reader.AtEnd){return false;}
            if(Whole){Value=Math.Round(Value,MidpointRounding.AwayFromZero);}
            Number=Plain(Value);
            return true;
        }catch(Exception Error)when(Error is FormatException or OverflowException or DivideByZeroException){
            return false;
        }
    }

    /// <summary>式の途中かどうか。使える文字だけなら、まだ誤りとはしない。</summary>
    public static bool MayContinue(string Text)=>Normalize(Text).All(Letter=>char.IsAsciiDigit(Letter)||"+-*/(). eE".Contains(Letter));

    /// <summary>表示用に小数の桁を減らす。整数の部分は削らず、末尾の 0 は付けない。</summary>
    public static string Shorten(string Number,int Digits){
        if(!decimal.TryParse(Number,NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)){return Number;}
        return Plain(Math.Round(Value,Digits,MidpointRounding.AwayFromZero));
    }

    /// <summary>値を足す。大きすぎて計算できない値は、そのまま返す。</summary>
    public static string Add(string Number,decimal Amount,bool Whole){
        if(!decimal.TryParse(Number,NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)){return Number;}
        try{
            Value+=Amount;
        }catch(OverflowException){
            return Number;
        }
        if(Whole){Value=Math.Round(Value,MidpointRounding.AwayFromZero);}
        return Plain(Value);
    }

    private static string Plain(decimal Value){
        var Text=Value.ToString(CultureInfo.InvariantCulture);
        if(Text.Contains('.')){Text=Text.TrimEnd('0').TrimEnd('.');}
        if(Text=="-0"){return "0";}
        return Text;
    }

    private static bool IsJsonNumber(string Text){
        try{return JsonNode.Parse(Text)?.GetValueKind()==JsonValueKind.Number;}
        catch(JsonException){return false;}
    }

    /// <summary>四則演算とかっこだけの式。</summary>
    private sealed class Expression(string Text){
        private const int MaximumDepth=64;
        private int At;
        private int Depth;
        internal bool AtEnd{get{this.Skip();return this.At>=Text.Length;}}

        private void Skip(){
            while(this.At<Text.Length&&Text[this.At]==' '){this.At++;}
        }
        private bool Take(char Letter){
            this.Skip();
            if(this.At>=Text.Length||Text[this.At]!=Letter){return false;}
            this.At++;
            return true;
        }
        internal decimal Sum(){
            var Value=this.Product();
            while(true){
                if(this.Take('+')){Value+=this.Product();}
                else if(this.Take('-')){Value-=this.Product();}
                else{return Value;}
            }
        }
        private decimal Product(){
            var Value=this.Unit();
            while(true){
                if(this.Take('*')){Value*=this.Unit();}
                else if(this.Take('/')){Value/=this.Unit();}
                else{return Value;}
            }
        }
        private decimal Unit(){
            if(++this.Depth>MaximumDepth){throw new FormatException();}
            try{
                if(this.Take('-')){return -this.Unit();}
                if(this.Take('+')){return this.Unit();}
                if(this.Take('(')){
                    var Inner=this.Sum();
                    if(!this.Take(')')){throw new FormatException();}
                    return Inner;
                }
                this.Skip();
                var Start=this.At;
                while(this.At<Text.Length&&(char.IsAsciiDigit(Text[this.At])||Text[this.At]=='.')){this.At++;}
                if(this.At>Start&&this.At<Text.Length&&Text[this.At] is 'e' or 'E'){
                    this.At++;
                    if(this.At<Text.Length&&Text[this.At] is '+' or '-'){this.At++;}
                    while(this.At<Text.Length&&char.IsAsciiDigit(Text[this.At])){this.At++;}
                }
                return decimal.Parse(Text.AsSpan(Start,this.At-Start),NumberStyles.Float,CultureInfo.InvariantCulture);
            }finally{this.Depth--;}
        }
    }
}
