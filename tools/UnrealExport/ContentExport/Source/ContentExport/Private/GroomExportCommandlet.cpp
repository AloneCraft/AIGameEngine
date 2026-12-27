#include "GroomExportCommandlet.h"
#include "AssetRegistry/AssetRegistryModule.h"
#include "GroomAsset.h"
#include "HairStrandsDatas.h"
#include "HAL/FileManager.h"
#include "Materials/MaterialInterface.h"
#include "Misc/Parse.h"
#include "Misc/Paths.h"
#include "Modules/ModuleManager.h"
#include "Serialization/Archive.h"
IMPLEMENT_MODULE(FDefaultModuleImpl,ContentExport)
int32 UGroomExportCommandlet::Main(const FString& Params){
    FString Out;
    if(!FParse::Value(*Params,TEXT("Out="),Out)){
        UE_LOG(LogTemp,Error,TEXT("GROOM_EXPORT -Out= がありません"));
        return 2;
    }
    FString Root=TEXT("/Game");
    FParse::Value(*Params,TEXT("Root="),Root);
    IAssetRegistry& Registry=FModuleManager::LoadModuleChecked<FAssetRegistryModule>(TEXT("AssetRegistry")).Get();
    Registry.SearchAllAssets(true);
    FARFilter Filter;
    Filter.ClassPaths.Add(UGroomAsset::StaticClass()->GetClassPathName());
    Filter.PackagePaths.Add(*Root);
    Filter.bRecursivePaths=true;
    TArray<FAssetData> Assets;
    Registry.GetAssets(Filter,Assets);
    int32 Failed=0;
    for(const FAssetData& Data:Assets){
        UGroomAsset* Groom=Cast<UGroomAsset>(Data.GetAsset());
        if(!Groom){
            Failed++;
            UE_LOG(LogTemp,Error,TEXT("GROOM_EXPORT 読めない %s"),*Data.PackageName.ToString());
            continue;
        }
        const FHairDescriptionGroups& Groups=Groom->GetHairDescriptionGroups();
        const FString Path=FPaths::Combine(Out,Data.PackageName.ToString().RightChop(1)+TEXT(".groom"));
        TUniquePtr<FArchive> File(IFileManager::Get().CreateFileWriter(*Path));
        if(!File){
            Failed++;
            UE_LOG(LogTemp,Error,TEXT("GROOM_EXPORT 書けない %s"),*Path);
            continue;
        }
        File->Serialize(const_cast<ANSICHAR*>("CGRM"),4);
        int32 Version=2;
        int32 Count=Groups.HairGroups.Num();
        *File<<Version<<Count;
        int64 Strands=0;
        for(int32 Index=0;Index<Count;Index++){
            const FHairStrandsRawDatas& Hair=Groups.HairGroups[Index].Strands;
            // 材質の設定で太さを決めているときは、いちばん太い点がその太さになるよう掛ける。
            float Scale=1.0f;
            // 束の材質と、物理で揺れるか。
            FString Material;
            uint8 Moves=0;
            const TArray<FHairGroupsPhysics>& Physics=Groom->GetHairGroupsPhysics();
            if(Physics.IsValidIndex(Index)&&Physics[Index].SolverSettings.EnableSimulation){ Moves=1; }
            // いちばん近い見え方の設定が、素材全体の設定より強い。
            const TArray<FHairGroupsLOD>& Levels=Groom->GetHairGroupsLOD();
            if(Levels.IsValidIndex(Index)&&Levels[Index].LODs.Num()>0&&Levels[Index].LODs[0].Simulation!=EGroomOverrideType::Auto){ Moves=Levels[Index].LODs[0].Simulation==EGroomOverrideType::Enable?1:0; }
            const TArray<FHairGroupsRendering>& Rendering=Groom->GetHairGroupsRendering();
            if(Rendering.IsValidIndex(Index)&&Rendering[Index].GeometrySettings.HairWidth_Override){
                float Widest=0.0f;
                for(const float Radius:Hair.StrandsPoints.PointsRadius){ Widest=FMath::Max(Widest,Radius); }
                if(Widest>0.0f){ Scale=Rendering[Index].GeometrySettings.HairWidth*0.5f/Widest; }
            }
            if(Rendering.IsValidIndex(Index)){
                for(const FHairGroupsMaterial& Slot:Groom->GetHairGroupsMaterials()){
                    if(Slot.SlotName==Rendering[Index].MaterialSlotName&&Slot.Material){ Material=Slot.Material->GetPathName(); }
                }
            }
            FTCHARToUTF8 Name(*Material);
            int32 Length=Name.Length();
            *File<<Length;
            File->Serialize(const_cast<ANSICHAR*>(reinterpret_cast<const ANSICHAR*>(Name.Get())),Length);
            *File<<Moves;
            int32 Curves=Hair.StrandsCurves.Num();
            Strands+=Curves;
            *File<<Curves;
            for(int32 Curve=0;Curve<Curves;Curve++){
                int32 Points=Hair.StrandsCurves.CurvesCount[Curve];
                *File<<Points;
            }
            for(int32 Curve=0;Curve<Curves;Curve++){
                const uint32 First=Hair.StrandsCurves.CurvesOffset[Curve];
                for(uint32 Point=First;Point<First+Hair.StrandsCurves.CurvesCount[Curve];Point++){
                    FVector3f Position=Hair.StrandsPoints.PointsPosition[Point];
                    float Radius=0.0f;
                    if(Hair.StrandsPoints.PointsRadius.IsValidIndex(Point)){ Radius=Hair.StrandsPoints.PointsRadius[Point]*Scale; }
                    *File<<Position.X<<Position.Y<<Position.Z<<Radius;
                }
            }
        }
        File->Close();
        UE_LOG(LogTemp,Display,TEXT("GROOM_EXPORT %s 束 %d 毛 %lld"),*Data.PackageName.ToString(),Count,Strands);
    }
    UE_LOG(LogTemp,Display,TEXT("GROOM_EXPORT_DONE %d 失敗 %d"),Assets.Num(),Failed);
    return Failed>0?1:0;
}
