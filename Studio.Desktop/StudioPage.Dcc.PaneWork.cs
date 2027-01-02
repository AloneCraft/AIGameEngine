using Microsoft.UI.Xaml.Controls.Primitives;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>時間のかかる計算を、画面を止めずに行う。終わる前に次を頼んだら、前の結果は捨てる。</summary>
internal sealed class DccPaneWork{
    private readonly Action<string> Notify;
    private int Latest;
    private int Left;

    internal DccPaneWork(Action<string> Notify)=>this.Notify=Notify;

    internal bool IsBusy=>this.Left>0;

    /// <summary>待っている結果があれば、届いても使わない。</summary>
    internal void Forget()=>this.Latest++;

    /// <param name="Work">画面の部品に触らない計算。</param>
    /// <param name="Show">結果を画面に出す。</param>
    /// <param name="Failed">失敗したときに、画面を元に戻す。</param>
    internal async void Run<T>(Func<T> Work,Action<T> Show,Action? Failed=null){
        var Mine=++this.Latest;
        this.Left++;
        try{
            T Result;
            try{
                Result=await Task.Run(Work);
            }finally{this.Left--;}
            if(Mine==this.Latest){Show(Result);}
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            if(Mine!=this.Latest){return;}
            Failed?.Invoke();
            this.Notify(Error.Message);
        }
    }
}

/// <summary>1 つの道具の中で、画面を切り替えるボタン。</summary>
internal static class DccPaneTabs{
    internal static IEnumerable<ToggleButton> Make(int Shown,Action<int> Switch,params ReadOnlySpan<(string Icon,string Label)> Items){
        var Result=new List<ToggleButton>();
        for(var Index=0;Index<Items.Length;Index++){
            var Mine=Index;
            ToggleButton? Made=null;
            Made=DccPaneParts.Toggle(Items[Index].Icon,Items[Index].Label,()=>{
                Made!.IsChecked=Mine==Shown;
                if(Mine!=Shown){Switch(Mine);}
            });
            Made.IsChecked=Mine==Shown;
            Result.Add(Made);
        }
        return Result;
    }
}

/// <summary>数の多い一覧から 1 つ選ぶ。文字を打つと絞れる。</summary>
internal static class DccPicker{
    private const int MostShown=60;

    internal static void Show(FrameworkElement Anchor,string Label,string Icon,IReadOnlyList<(string Text,string Note,string Value)> Items,Action<string> Notify,Action<string> Choose){
        var Search=new TextBox{PlaceholderText=T("絞る文字","Filter text","Filtrar","筛选文字","거를 글자"),MinWidth=UiScale.Size(300)};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Search,T(Label+"を絞る文字","Filter "+Label,"Filtrar "+Label,"筛选"+Label,Label+" 거를 글자"));
        var Rows=new StackPanel{Spacing=UiScale.Gap};
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Text(Label,Quiet:true));
        Panel.Children.Add(Search);
        Panel.Children.Add(new ScrollViewer{Content=Rows,MaxHeight=UiScale.Size(360)});
        var Popup=Ui.Flyout(Panel);
        void Fill(){
            Rows.Children.Clear();
            var Found=Items.Where(Item=>Item.Text.Contains(Search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach(var Item in Found.Take(MostShown)){
                var Made=Ui.Button(Icon,Item.Text,()=>{
                    Popup.Hide();
                    DccRecipeBar.Attempt(Notify,()=>Choose(Item.Value));
                });
                Made.HorizontalAlignment=HorizontalAlignment.Stretch;
                if(Item.Note.Length>0){ToolTipService.SetToolTip(Made,Item.Note);}
                Rows.Children.Add(Made);
            }
            if(Found.Length>MostShown){Rows.Children.Add(DccPaneParts.Note(T($"ほかに {Found.Length-MostShown} 個あります。文字を打って絞ってください。",$"{Found.Length-MostShown} more. Type to filter.",$"{Found.Length-MostShown} más. Escriba para filtrar.",$"还有 {Found.Length-MostShown} 个。请输入文字筛选。",$"{Found.Length-MostShown}개 더 있습니다. 글자를 쳐서 좁히세요.")));}
            if(Found.Length==0){Rows.Children.Add(DccPaneParts.Note(T("当てはまる物がありません。","Nothing matches.","No hay coincidencias.","没有符合的项目。","해당하는 것이 없습니다.")));}
        }
        Search.TextChanged+=(_,_)=>Fill();
        Fill();
        Popup.ShowAt(Anchor);
    }
}
