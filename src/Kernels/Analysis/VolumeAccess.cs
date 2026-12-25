namespace CSharpGameEngine.Kernels;

/// <summary>関数が、立体の格子のほかの目から、どの値を読むか。</summary>
internal static class VolumeAccess {
    internal static HashSet<KernelMember>ReadsOf(KernelFunction Function){
        var Found=new HashSet<KernelMember>();
        Visit(Function,Found,[]);
        return Found;
    }
    private static void Visit(KernelFunction Function,HashSet<KernelMember>Found,HashSet<KernelFunction>Done){
        if(!Done.Add(Function)){ return; }
        Visit(Function.Body,Found);
        foreach(var Called in Function.Calls){ Visit(Called,Found,Done); }
    }
    private static void Visit(IReadOnlyList<KernelStatement>Statements,HashSet<KernelMember>Found){
        foreach(var Statement in Statements){
            foreach(var Value in Statement.Reads){ Visit(Value,Found); }
            if(Statement is CallStatement Call){
                foreach(var Value in Call.Arguments){ Visit(Value,Found); }
            }
            foreach(var Body in Statement.Bodies){ Visit(Body,Found); }
        }
    }
    private static void Visit(KernelExpression Value,HashSet<KernelMember>Found){
        if(Value is MemberExpression { Target:VolumeExpression { Read:VolumeRead.Cell or VolumeRead.Place } } Part){
            Found.Add(Part.Member);
            Value=Part.Target;
        }else if(Value is VolumeExpression { Read:VolumeRead.Cell or VolumeRead.Place } Whole){
            Found.UnionWith(Whole.Type.Members);
        }
        foreach(var Child in Value.Children){ Visit(Child,Found); }
    }
}
