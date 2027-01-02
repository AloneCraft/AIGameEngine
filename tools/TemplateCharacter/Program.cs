using System.Numerics;
namespace AIGameEngine.TemplateCharacter;

internal static class Program{
    private static int Main(string[] Args){
        if(Args.Length is <2 or >3){
            Console.Error.WriteLine("使い方: TemplateCharacter <骨を読む GLB> <書き出す GLB> [確認の絵.png]");
            return 2;
        }
        var Skeleton=AIGameEngine.TemplateCharacter.Skeleton.Read(Args[0]);
        var Design=new Hinagata(Skeleton);
        var Groups=Hinagata.Paints.Select(Paint=>(Paint,Mesh:new Mesh())).ToArray();
        foreach(var (Part,Mesh) in Design.Build().AsParallel().AsOrdered().Select(Part=>(Part,Surface.Build(Part)))){
            Groups.First(Group=>Group.Paint.Name==Part.Material).Mesh.Add(Mesh);
        }
        GlbWriter.Write(Args[1],Skeleton,Groups);
        foreach(var (Paint,Mesh) in Groups){
            Console.WriteLine($"{Paint.Name}: {Mesh.Vertices.Count} 点, {Mesh.Indices.Count/3} 面");
        }
        Console.WriteLine($"合計 {Groups.Sum(Group=>Group.Mesh.Indices.Count)/3} 面, {new FileInfo(Args[1]).Length} バイト");
        if(Args.Length==3){
            Preview.Write(Args[2],Groups,Design.HeadCenter,(Skeleton.At("hand_l")+Skeleton.At("middle_02_l"))/2);
        }
        return 0;
    }
}
