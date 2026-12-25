namespace CSharpGameEngine.Kernels;

/// <summary>関数が、引数 1 つのどの値を読み、どの値を書くか。</summary>
internal sealed class ElementAccess {
    private readonly HashSet<KernelMember>ReadMembers=[];
    private readonly HashSet<KernelMember>WrittenMembers=[];
    internal IReadOnlyCollection<KernelMember>Reads=>this.ReadMembers;
    internal IReadOnlyCollection<KernelMember>Writes=>this.WrittenMembers;
    /// <summary>値を持たない型の引数も含めて、何かを読むか。</summary>
    private bool ReadsAny;
    private bool WritesAny;

    /// <summary>同じ関数を何度も調べないように、結果を覚えておく。</summary>
    internal sealed class Analyzer {
        private readonly Dictionary<KernelVariable,ElementAccess>Known=[];

        internal ElementAccess Of(KernelFunction Function,int Parameter){
            var Variable=Function.Parameters[Parameter];
            if(!this.Known.TryGetValue(Variable,out var Access)){
                Access=new();
                this.Known[Variable]=Access;
                this.Visit(Function.Body,Variable,Access);
            }
            return Access;
        }

        private void Visit(IReadOnlyList<KernelStatement>Statements,KernelVariable Variable,ElementAccess Access){
            foreach(var Statement in Statements){
                foreach(var Value in Statement.Reads){ this.Read(Value,Variable,Access); }
                if(Statement is AssignStatement Assign&&TryRoot(Assign.Place,Variable,out var Member)){ Access.Write(Member,Variable.Type); }
                if(Statement is CallStatement Call){ this.Pass(Call.Function,Call.Arguments,Variable,Access); }
                foreach(var Body in Statement.Bodies){ this.Visit(Body,Variable,Access); }
            }
        }

        private void Read(KernelExpression Value,KernelVariable Variable,ElementAccess Access){
            if(TryRoot(Value,Variable,out var Member)){
                Access.Read(Member,Variable.Type);
            }else if(Value is CallExpression Call){
                this.Pass(Call.Function,Call.Arguments,Variable,Access);
            }else{
                foreach(var Child in Value.Children){ this.Read(Child,Variable,Access); }
            }
        }

        /// <summary>渡した先が読む値と書く値だけを数える。</summary>
        private void Pass(KernelFunction Function,IReadOnlyList<KernelExpression>Arguments,KernelVariable Variable,ElementAccess Access){
            for(var Index=0;Index<Arguments.Count;Index++){
                if(!TryRoot(Arguments[Index],Variable,out var Member)){
                    this.Read(Arguments[Index],Variable,Access);
                    continue;
                }
                var Inner=this.Of(Function,Index);
                if(Member==null){
                    Access.ReadMembers.UnionWith(Inner.ReadMembers);
                    Access.ReadsAny|=Inner.ReadsAny;
                }else if(Inner.ReadsAny){
                    Access.Read(Member,Variable.Type);
                }
                if(!Function.Parameters[Index].IsReference){ continue; }
                if(Member==null){
                    Access.WrittenMembers.UnionWith(Inner.WrittenMembers);
                    Access.WritesAny|=Inner.WritesAny;
                }else if(Inner.WritesAny){
                    Access.Write(Member,Variable.Type);
                }
            }
        }
    }

    private void Read(KernelMember?Member,KernelType Type){
        this.ReadsAny=true;
        Include(this.ReadMembers,Member,Type);
    }
    private void Write(KernelMember?Member,KernelType Type){
        this.WritesAny=true;
        Include(this.WrittenMembers,Member,Type);
    }
    private static void Include(HashSet<KernelMember>Target,KernelMember?Member,KernelType Type){
        if(Member==null){
            Target.UnionWith(Type.Members);
        }else{
            Target.Add(Member);
        }
    }

    /// <summary>変数そのものか、その中の値か。<paramref name="Member"/> は一番外側の値で、全体なら null。</summary>
    private static bool TryRoot(KernelExpression Value,KernelVariable Variable,out KernelMember?Member){
        Member=null;
        while(Value is MemberExpression Inner){
            Member=Inner.Member;
            Value=Inner.Target;
        }
        return Value is VariableExpression Whole&&Whole.Variable==Variable;
    }
}
