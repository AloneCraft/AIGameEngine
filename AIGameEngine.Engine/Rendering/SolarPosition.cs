using System.Numerics;

namespace AIGameEngine.Engine.Rendering;

public readonly record struct SolarAngles(float AzimuthDegrees,float ElevationDegrees) {
    public bool IsValid=>float.IsFinite(this.AzimuthDegrees)&&this.ElevationDegrees is >= -90 and <= 90;

    public Vector3 TowardSun(){
        var Azimuth=this.AzimuthDegrees*(MathF.PI/180);
        var Elevation=this.ElevationDegrees*(MathF.PI/180);
        var Horizontal=MathF.Cos(Elevation);
        return new(MathF.Sin(Azimuth)*Horizontal,MathF.Sin(Elevation),MathF.Cos(Azimuth)*Horizontal);
    }

    public static SolarAngles FromDirection(Vector3 TowardSun){
        var Direction=Vector3.Normalize(TowardSun);
        return new(Wrap(MathF.Atan2(Direction.X,Direction.Z)*180/MathF.PI),
            MathF.Asin(Math.Clamp(Direction.Y,-1,1))*180/MathF.PI);
    }

    public static float Wrap(float Degrees)=>((Degrees%360)+360)%360;
}

public static class SolarPosition {
    /// <summary>幾何学的な太陽位置。経度は東経が正。方位は北から東へ測り、大気による屈折を含めない。</summary>
    public static bool TryCalculate(int Year,int Month,int Day,float LocalHour,int UtcOffsetMinutes,
        float LatitudeDegrees,float LongitudeDegrees,float NorthDegrees,out SolarAngles Angles){
        Angles=default;
        if(Year is < 1 or > 9999||Month is < 1 or > 12||Day<1||Day>DateTime.DaysInMonth(Year,Month)
            ||!(LocalHour>=0&&LocalHour<24)||UtcOffsetMinutes is < -840 or > 840
            ||!(LatitudeDegrees>=-90&&LatitudeDegrees<=90)||!(LongitudeDegrees>=-180&&LongitudeDegrees<=180)
            ||!float.IsFinite(NorthDegrees)){return false;}

        // アルマナックの近似。整数日の累積角をナノ度で1周に収めてから、日内の角度を加える。
        var Date=new DateTime(Year,Month,Day);
        var WholeDays=(Date-new DateTime(2000,1,1)).Days;
        var DayFraction=((LocalHour-12)-UtcOffsetMinutes/60f)/24;
        const float Rad=MathF.PI/180;
        var MeanLongitude=DailyAngle(280_460_000_000L,985_647_400L);
        var Anomaly=DailyAngle(357_528_000_000L,985_600_300L)*Rad;
        var Ecliptic=(MeanLongitude+1.915f*MathF.Sin(Anomaly)+.020f*MathF.Sin(2*Anomaly))*Rad;
        var Obliquity=(23.439f-.0000004f*(WholeDays+DayFraction))*Rad;
        var RightAscension=MathF.Atan2(MathF.Cos(Obliquity)*MathF.Sin(Ecliptic),MathF.Cos(Ecliptic));
        var Declination=MathF.Asin(MathF.Sin(Obliquity)*MathF.Sin(Ecliptic));
        var HourAngle=(DailyAngle(280_460_618_370L,360_985_647_366L)+LongitudeDegrees)*Rad-RightAscension;
        var Latitude=LatitudeDegrees*Rad;
        var East=-MathF.Cos(Declination)*MathF.Sin(HourAngle);
        var North=MathF.Cos(Latitude)*MathF.Sin(Declination)-MathF.Sin(Latitude)*MathF.Cos(Declination)*MathF.Cos(HourAngle);
        var Up=MathF.Sin(Latitude)*MathF.Sin(Declination)+MathF.Cos(Latitude)*MathF.Cos(Declination)*MathF.Cos(HourAngle);
        Angles=new(SolarAngles.Wrap(MathF.Atan2(East,North)/Rad+NorthDegrees),
            MathF.Atan2(Up,MathF.Sqrt(East*East+North*North))/Rad);
        return true;

        float DailyAngle(long Base,long PerDay)=>
            ((Base+WholeDays*PerDay)%360_000_000_000L)*1e-9f+(PerDay*1e-9f)*DayFraction;
    }
}
