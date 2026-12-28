#include "AssetCompilingManager.h"
#include "Containers/Ticker.h"
#include "Engine/Engine.h"
#include "Engine/World.h"
#include "GameFramework/PlayerController.h"
#include "Misc/CommandLine.h"
#include "Misc/Paths.h"
#include "Misc/Parse.h"
#include "Modules/ModuleManager.h"
#include "ShaderCompiler.h"
#include "UnrealClient.h"
DEFINE_LOG_CATEGORY_STATIC(LogContentTour,Log,All);
/// 使い方：-game に続けて -TourStops="名前:x y z 上下 左右;…" -TourOut=フォルダー [-TourSeconds=1 か所の秒数] [-TourBefore="命令,…"]。
/// 位置は cm、向きは度。全部撮ったら終わる。
class FContentTourModule:public IModuleInterface{
    struct FStop{ FString Name;FString Place; };
    TArray<FStop> Stops;
    FString Out,Before;
    double Seconds=3;
    int32 At=-1;
    double Since=0;
    bool bAsked=false,bReady=false;
    FTSTicker::FDelegateHandle Handle;
public:
    virtual void StartupModule() override{
        FString List;
        if(!FParse::Value(FCommandLine::Get(),TEXT("-TourStops="),List,false)||!FParse::Value(FCommandLine::Get(),TEXT("-TourOut="),Out,false)){ return; }
        FParse::Value(FCommandLine::Get(),TEXT("-TourSeconds="),Seconds);
        FParse::Value(FCommandLine::Get(),TEXT("-TourBefore="),Before,false);
        TArray<FString> Items;
        List.ParseIntoArray(Items,TEXT(";"));
        for(const FString& Item:Items){
            FStop Stop;
            if(Item.Split(TEXT(":"),&Stop.Name,&Stop.Place)){ Stops.Add(Stop); } else { UE_LOG(LogContentTour,Error,TEXT("読めない場所：%s"),*Item); }
        }
        Handle=FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateRaw(this,&FContentTourModule::Step));
    }
    virtual void ShutdownModule() override{ FTSTicker::GetCoreTicker().RemoveTicker(Handle); }
private:
    static APlayerController* Player(){
        if(!GEngine){ return nullptr; }
        for(const FWorldContext& Context:GEngine->GetWorldContexts()){
            UWorld* World=Context.World();
            if(World&&World->IsGameWorld()&&World->HasBegunPlay()){ return World->GetFirstPlayerController(); }
        }
        return nullptr;
    }
    bool Step(float){
        APlayerController* Eye=Player();
        if(!Eye||!Eye->GetPawnOrSpectator()){ return true; }
        const double Now=Eye->GetWorld()->GetTimeSeconds();
        if(At<0){
            TArray<FString> Lines;
            Before.ParseIntoArray(Lines,TEXT(","));
            for(const FString& Line:Lines){ Eye->ConsoleCommand(Line); }
            return this->Go(Eye,Now);
        }
        if(Now-Since<Seconds){ return true; }
        if(!bReady){
            // 映る物の計算が翻訳中だと、代わりの絵が写る。終わるまで待ってから、もう 1 度時間を進める。
            bReady=!GShaderCompilingManager->IsCompiling()&&FAssetCompilingManager::Get().GetNumRemainingAssets()==0;
            if(!bReady){
                UE_LOG(LogContentTour,Display,TEXT("TOUR_WAIT %s %d %d"),*Stops[At].Name,GShaderCompilingManager->GetNumRemainingJobs(),FAssetCompilingManager::Get().GetNumRemainingAssets());
                GShaderCompilingManager->FinishAllCompilation();
                FAssetCompilingManager::Get().FinishAllCompilation();
                Since=Now;
                return true;
            }
        }
        if(!bAsked){
            FScreenshotRequest::RequestScreenshot(FPaths::Combine(Out,Stops[At].Name+TEXT(".png")),false,false);
            bAsked=true;
            return true;
        }
        if(FScreenshotRequest::IsScreenshotRequested()){ return true; }
        return this->Go(Eye,Now);
    }
    /// 次の場所へ移る。もう無ければ終わる。
    bool Go(APlayerController* Eye,double Now){
        At++;
        bAsked=bReady=false;
        Since=Now;
        if(!Stops.IsValidIndex(At)){
            UE_LOG(LogContentTour,Display,TEXT("TOUR_DONE %d"),Stops.Num());
            FPlatformMisc::RequestExit(false);
            return false;
        }
        Eye->ConsoleCommand(FString::Printf(TEXT("BugItGo %s 0"),*Stops[At].Place));
        return true;
    }
};
IMPLEMENT_MODULE(FContentTourModule,ContentTour)
