namespace CSharpGameEngine.Numerics;
/// <summary>位置をそろえる格子。画面の横と縦の向き（長さ 1）と、1 点の幅。</summary>
public readonly record struct PixelGrid(Logical.Vector3 Right,Logical.Vector3 Up,LogicalScalar Step);
/// <summary>描画に使う位置を、画面の 1 点の幅にそろえる。</summary>
public static class PixelSnap{
    /// <summary><paramref name="Right"/> と <paramref name="Up"/> の向きの位置を、<paramref name="Step"/> の倍数へ切り下げる。奥行きは変えない。</summary>
    public static Logical.Vector3 Snap(Logical.Vector3 Position,Logical.Vector3 Right,Logical.Vector3 Up,LogicalScalar Step){
        return Position-Right*Excess(Logical.Vector3.Dot(Position,Right),Step)-Up*Excess(Logical.Vector3.Dot(Position,Up),Step);
    }
    private static LogicalScalar Excess(LogicalScalar Value,LogicalScalar Step){
        var Result=Value%Step;
        if(Result.CompareTo(LogicalScalar.Zero)<0){ Result+=Step; }
        return Result;
    }
}
