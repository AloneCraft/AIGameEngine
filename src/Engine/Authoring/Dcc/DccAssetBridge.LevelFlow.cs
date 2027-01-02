using System.Globalization;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>動線を調べる条件と、調べた結果の文を保存する。</summary>
    /// <param name="Report">シーンを調べた結果。まだ調べていなければ null で、条件だけを保存する。</param>
    public static DccSavedAssetResult SaveLevelFlowAsset(string GameDirectory,DccLevelFlowRecipe Recipe,DccLevelFlowReport? Report=null){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        if(Report?.IsSample==true){throw new InvalidOperationException(T("見本の迷路の結果は、保存できません。シーンを調べてください。","Results from the sample maze cannot be saved. Inspect a scene.","No se pueden guardar los resultados del laberinto de muestra. Analiza una escena.","示例迷宫的结果无法保存。请检查场景。","견본 미로의 결과는 저장할 수 없습니다. 씬을 조사하세요."));}
        var Stem=SanitizeFileStem(Recipe.Name,"stage_flow");
        var Rel=$"{DccLevelFlowRecipe.Folder}/{Stem}{DccLevelFlowRecipe.Suffix}";
        var Full=Path.Combine(GameDirectory,DccLevelFlowRecipe.Folder,Stem+DccLevelFlowRecipe.Suffix);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        if(Report==null){return new DccSavedAssetResult(Rel,Full,[]);}
        var Side=$"{DccLevelFlowRecipe.Folder}/{Stem}.navflow.txt";
        File.WriteAllText(Path.Combine(GameDirectory,Side),DescribeFlow(Report),new UTF8Encoding(false));
        return new DccSavedAssetResult(Rel,Full,[Side]);
    }

    private static string DescribeFlow(DccLevelFlowReport Report){
        var Text=new StringBuilder(Report.Summary).Append('\n');
        void Point(string Label,System.Numerics.Vector3 Place)=>
            Text.Append(CultureInfo.InvariantCulture,$"{Label}: R={Place.X:0.00} U={Place.Y:0.00} F={Place.Z:0.00}\n");
        foreach(var Note in Report.Notes){Text.Append(T("注意: ","Note: ","Aviso: ","注意：","주의: ")).Append(Note).Append('\n');}
        foreach(var Narrow in Report.Narrows){Point(T(string.Create(CultureInfo.InvariantCulture,$"狭い所（幅 {Narrow.WidthMeters:0.00}m）"),string.Create(CultureInfo.InvariantCulture,$"Narrow spot (width {Narrow.WidthMeters:0.00}m)"),string.Create(CultureInfo.InvariantCulture,$"Paso estrecho (ancho {Narrow.WidthMeters:0.00}m)"),string.Create(CultureInfo.InvariantCulture,$"狭窄处（宽 {Narrow.WidthMeters:0.00}m）"),string.Create(CultureInfo.InvariantCulture,$"좁은 곳(폭 {Narrow.WidthMeters:0.00}m)")),Narrow.Place);}
        foreach(var Island in Report.Islands){
            var Kind=T("行けない場所","Unreachable place","Lugar inaccesible","无法到达处","갈 수 없는 곳");
            if(Island.IsRaised){Kind=T("高くて登れない所","Too high to climb","Demasiado alto para subir","太高爬不上处","높아서 오를 수 없는 곳");}
            Point(string.Create(CultureInfo.InvariantCulture,$"{Kind}（{Island.AreaSquareMeters:0.0}m²）"),Island.Place);
        }
        foreach(var Place in Report.Route){Point(T("道","Route","Ruta","路线","경로"),Place);}
        return Text.ToString();
    }
}
