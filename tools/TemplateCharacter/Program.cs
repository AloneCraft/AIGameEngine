namespace AIGameEngine.TemplateCharacter;

internal static class Program{
    private static int Main(string[] Args){
        if(Args.Length is <2 or >3){
            Console.Error.WriteLine("使い方: TemplateCharacter <骨を読む GLB> <書き出す GLB> [確認の絵.png]");
            return 2;
        }
        var Bones=Skeleton.Read(Args[0]);
        var Design=new Hinagata(Bones);
        var Groups=Hinagata.Paints.Select(Paint=>(Paint,Mesh:new Mesh())).ToArray();
        foreach(var (Material,Mesh) in Design.Build().AsParallel().AsOrdered().Select(Part=>(Part.Material,Surface.Build(Part)))){
            Groups.First(Group=>Group.Paint.Name==Material).Mesh.Add(Mesh);
        }
        GlbWriter.Write(Args[1],Hinagata.Name,Bones,Groups);
        foreach(var (Paint,Mesh) in Groups){
            Console.WriteLine($"{Paint.Name}: {Mesh.Vertices.Count} 点, {Mesh.Indices.Count/3} 面");
        }
        Console.WriteLine($"合計 {Groups.Sum(Group=>Group.Mesh.Indices.Count)/3} 面, {new FileInfo(Args[1]).Length} バイト");
        if(Args.Length==3){
            Preview.Write(Args[2],Groups,Design.HeadCenter,Design.HandCenter);
        }
        return 0;
    }
}
