namespace AIGameEngine.Studio;
internal static class StudioNumberFormat{
    internal const int DefaultDigits=2;
    internal const int MaxDigits=12;
    internal static bool IsCoordinateMember(string name)=>name is
        "Position"or"Location"or"Translation"or"Center"or"Origin"or"PlaneOrigin"or
        "DomainOrigin"or"Pivot"or"Offset"or"LocalOffset"or"TargetOffset"or"BodyOffset"or
        "SocketOffset"or"Destination"or"Waypoint";
    internal static string Coordinate(string value,int digits){
        var parts=Split(value,digits);
        return parts.Normal+parts.Faint+parts.Exponent;
    }
    // JSON の桁を文字のまま扱い、Logical192 の末尾も表示・編集の往復で保持する。
    internal static(string Normal,string Faint,string Exponent)Split(string value,int digits){
        digits=Math.Clamp(digits,0,MaxDigits);
        var exponentAt=value.IndexOfAny(['e','E']);
        string mantissa;
        if(exponentAt<0){
            mantissa=value;
        }else{
            mantissa=value[..exponentAt];
        }
        string exponent;
        if(exponentAt<0){
            exponent="";
        }else{
            exponent=value[exponentAt..];
        }
        var point=mantissa.IndexOf('.');
        string integer;
        if(point<0){
            integer=mantissa;
        }else{
            integer=mantissa[..point];
        }
        string fraction;
        if(point<0){
            fraction="";
        }else{
            fraction=mantissa[(point+1)..];
        }
        int first;
        if(integer.StartsWith('-')){
            first=1;
        }else{
            first=0;
        }
        if(integer.Length==first||!integer.AsSpan(first).ContainsOnlyDigits()||
            !fraction.AsSpan().ContainsOnlyDigits()){return(value,"","");}
        var visible=Math.Min(digits,fraction.Length);
        string normal;
        if(digits==0){
            normal=integer;
        }else{
            normal=integer+"."+fraction[..visible].PadRight(digits,'0');
        }
        var faint=fraction[visible..];
        if(digits==0&&faint.Length>0){faint="."+faint;}
        return(normal,faint,exponent);
    }
    private static bool ContainsOnlyDigits(this ReadOnlySpan<char>text){
        foreach(var c in text){if(!char.IsAsciiDigit(c)){return false;}}
        return true;
    }
}
