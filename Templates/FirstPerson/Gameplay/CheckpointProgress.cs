using CSharpGameEngine.Numerics;

namespace CgeFirstPerson;

public struct CheckpointCourse {
    public int RequiredCount;
    public int CollectedMask;
    public bool Finished;
    public readonly int Count=>System.Numerics.BitOperations.PopCount((uint)CollectedMask);
    public readonly bool ExitOpen=>Count>=RequiredCount;

    public bool TryCollect(int Number,Logical.Vector3 Player,Logical.Vector3 Center,Logical.Vector3 HalfExtents){
        if(Number is <1 or >2){return false;}
        int Bit=1<<(Number-1);
        if((CollectedMask&Bit)!=0||!Inside(Player.R,Center.R,HalfExtents.R)||
            !Inside(Player.U,Center.U,HalfExtents.U)||!Inside(Player.F,Center.F,HalfExtents.F)){return false;}
        CollectedMask|=Bit;
        return true;
    }

    internal static bool Inside(LogicalScalar Point,LogicalScalar Center,LogicalScalar Radius)=>
        LogicalScalar.TrySubtract(Point,Center,out var Offset)&&Offset>=-Radius&&Offset<=Radius;
}
