#include "NiagaraExportCommandlet.h"
#include "AssetRegistry/AssetRegistryModule.h"
#include "JsonObjectConverter.h"
#include "Misc/Base64.h"
#include "Misc/FileHelper.h"
#include "Misc/Parse.h"
#include "Misc/Paths.h"
#include "Modules/ModuleManager.h"
#include "NiagaraDataInterface.h"
#include "NiagaraEmitter.h"
#include "NiagaraComponentRendererProperties.h"
#include "NiagaraEmitterHandle.h"
#include "NiagaraRendererProperties.h"
#include "NiagaraSimulationStageBase.h"
#include "NiagaraScript.h"
#include "NiagaraSystem.h"
#include "Serialization/JsonSerializer.h"
#include "Serialization/JsonWriter.h"
#include "VectorField/VectorFieldStatic.h"
namespace{
    /** 構造体の項目を、一時の項目も含めてすべて書く。 */
    TSharedRef<FJsonObject> Fields(const UStruct* Type,const void* Values){
        TSharedRef<FJsonObject> Result=MakeShared<FJsonObject>();
        FJsonObjectConverter::UStructToJsonObject(Type,Values,Result,0,0);
        return Result;
    }
    /** 値の並びを、名前・型・値の組で書く。 */
    TArray<TSharedPtr<FJsonValue>> Variables(TConstArrayView<FNiagaraVariable> Items){
        TArray<TSharedPtr<FJsonValue>> Result;
        for(const FNiagaraVariable& Item:Items){
            TSharedRef<FJsonObject> One=MakeShared<FJsonObject>();
            One->SetStringField(TEXT("name"),Item.GetName().ToString());
            One->SetStringField(TEXT("type"),Item.GetType().GetName());
            if(Item.IsDataAllocated()){
                TArray<TSharedPtr<FJsonValue>> Data;
                for(int32 Index=0;Index<Item.GetAllocatedSizeInBytes();Index++){ Data.Add(MakeShared<FJsonValueNumber>(Item.GetData()[Index])); }
                One->SetArrayField(TEXT("data"),Data);
            }
            Result.Add(MakeShared<FJsonValueObject>(One));
        }
        return Result;
    }
    /** 部品 1 つの種類と、全部の項目。 */
    TSharedPtr<FJsonValue> Object(const UObject* Item){
        TSharedRef<FJsonObject> One=MakeShared<FJsonObject>();
        if(Item){
            One->SetStringField(TEXT("class"),Item->GetClass()->GetName());
            One->SetObjectField(TEXT("values"),Fields(Item->GetClass(),Item));
            if(const UNiagaraComponentRendererProperties* Component=Cast<UNiagaraComponentRendererProperties>(Item)){ One->SetField(TEXT("template"),Object(Component->TemplateComponent)); }
        }
        return MakeShared<FJsonValueObject>(One);
    }
    /** 計算の文を持たない軽い放出元。型の宣言が外に出ていないので、項目の名前でたどる。 */
    void Light(const UObject* Emitter,TSharedRef<FJsonObject> To){
        To->SetObjectField(TEXT("light"),Fields(Emitter->GetClass(),Emitter));
        const TPair<const TCHAR*,const TCHAR*> Names[]={ {TEXT("Modules"),TEXT("modules")},{TEXT("RendererProperties"),TEXT("renderers")} };
        for(const auto& Name:Names){
            TArray<TSharedPtr<FJsonValue>> Items;
            if(const FArrayProperty* Property=FindFProperty<FArrayProperty>(Emitter->GetClass(),Name.Key)){
                FScriptArrayHelper Values(Property,Property->ContainerPtrToValuePtr<void>(Emitter));
                for(int32 Index=0;Index<Values.Num();Index++){ Items.Add(Object(CastFieldChecked<FObjectProperty>(Property->Inner)->GetObjectPropertyValue(Values.GetRawPtr(Index)))); }
            }
            To->SetArrayField(Name.Value,Items);
        }
        if(const FObjectProperty* Template=FindFProperty<FObjectProperty>(Emitter->GetClass(),TEXT("EmitterTemplate"))){
            if(const UObject* Found=Template->GetObjectPropertyValue_InContainer(Emitter)){ To->SetStringField(TEXT("template"),Found->GetPathName()); }
        }
    }
    /** 外から変えられる値。値のほかに、つながっている物も書く。 */
    TArray<TSharedPtr<FJsonValue>> Exposed(const FNiagaraParameterStore& Store){
        TArray<TSharedPtr<FJsonValue>> Result;
        for(const FNiagaraVariableWithOffset& Item:Store.ReadParameterVariables()){
            TArray<FNiagaraVariable> Single;
            Single.Add(FNiagaraVariable(Item));
            if(!Item.IsDataInterface()&&!Item.IsUObject()){ Single[0].SetData(Store.GetParameterData(Item.Offset,Item.GetType())); }
            const TSharedPtr<FJsonObject> One=Variables(Single)[0]->AsObject();
            if(Item.IsDataInterface()){ One->SetField(TEXT("interface"),Object(Store.GetDataInterface(Item.Offset))); }
            if(Item.IsUObject()){ One->SetStringField(TEXT("object"),GetPathNameSafe(Store.GetUObject(Item.Offset))); }
            Result.Add(MakeShared<FJsonValueObject>(One));
        }
        return Result;
    }
    TSharedPtr<FJsonValue> Script(UNiagaraScript* Source){
        TSharedRef<FJsonObject> Result=MakeShared<FJsonObject>();
        Result->SetStringField(TEXT("name"),Source->GetName());
        Result->SetStringField(TEXT("usage"),StaticEnum<ENiagaraScriptUsage>()->GetNameStringByValue(static_cast<int64>(Source->GetUsage())));
        Result->SetStringField(TEXT("usageId"),Source->GetUsageId().ToString());
        const FNiagaraVMExecutableData& Data=Source->GetVMExecutableData();
        // 計算の文は、保存の対象ではない項目なので、一つずつ書く。
        Result->SetStringField(TEXT("hlsl"),Data.LastHlslTranslation);
        Result->SetStringField(TEXT("hlslGpu"),Data.LastHlslTranslationGPU);
        Result->SetArrayField(TEXT("parameters"),Variables(Data.Parameters.Parameters));
        Result->SetArrayField(TEXT("internal"),Variables(Data.InternalParameters.Parameters));
        Result->SetArrayField(TEXT("baked"),Variables(Data.BakedRapidIterationParameters));
        // 値を計算の文へ焼き込んでいない素材では、調整した値はこちらにだけある。
        Result->SetArrayField(TEXT("tuned"),Exposed(Source->RapidIterationParameters));
        TArray<FNiagaraVariable> Attributes;
        for(const auto& Item:Data.Attributes){ Attributes.Add(FNiagaraVariable(Item)); }
        Result->SetArrayField(TEXT("attributes"),Variables(Attributes));
        TArray<FNiagaraVariable> Written;
        for(const auto& Item:Data.AttributesWritten){ Written.Add(FNiagaraVariable(Item)); }
        Result->SetArrayField(TEXT("written"),Variables(Written));
        const TSharedRef<FJsonObject> All=Fields(FNiagaraVMExecutableData::StaticStruct(),&Data);
        for(const TCHAR* Name:{TEXT("dataInterfaceInfo"),TEXT("simulationStageMetaData"),TEXT("readDataSets"),TEXT("writeDataSets"),TEXT("lastCompileStatus"),TEXT("errorMsg"),TEXT("parameterCollectionPaths"),TEXT("additionalExternalFunctions")}){
            if(const TSharedPtr<FJsonValue> Found=All->TryGetField(Name)){ Result->SetField(Name,Found); }
        }
        TArray<TSharedPtr<FJsonValue>> Interfaces;
        for(const FNiagaraScriptDataInterfaceInfo& Item:Source->GetCachedDefaultDataInterfaces()){
            TSharedRef<FJsonObject> One=Fields(FNiagaraScriptDataInterfaceInfo::StaticStruct(),&Item);
            if(Item.DataInterface){
                One->SetStringField(TEXT("class"),Item.DataInterface->GetClass()->GetName());
                One->SetObjectField(TEXT("values"),Fields(Item.DataInterface->GetClass(),Item.DataInterface));
            }
            Interfaces.Add(MakeShared<FJsonValueObject>(One));
        }
        Result->SetArrayField(TEXT("interfaces"),Interfaces);
        return MakeShared<FJsonValueObject>(Result);
    }
    /** 粒を流す向きの箱（VectorField）。升ごとの値は、半分の精度の小数 4 個を並べた物。 */
    int32 Flows(IAssetRegistry& Registry,const FString& Out,const FString& Root){
        FARFilter Filter;
        Filter.ClassPaths.Add(UVectorFieldStatic::StaticClass()->GetClassPathName());
        for(const TCHAR* Path:{*Root,TEXT("/Niagara/VectorFields")}){ Filter.PackagePaths.Add(Path); }
        Filter.bRecursivePaths=true;
        TArray<FAssetData> Assets;
        Registry.GetAssets(Filter,Assets);
        int32 Failed=0;
        for(const FAssetData& Data:Assets){
            UVectorFieldStatic* Field=Cast<UVectorFieldStatic>(Data.GetAsset());
            const int64 Size=Field?int64(Field->SizeX)*Field->SizeY*Field->SizeZ*4*sizeof(FFloat16):0;
            if(Size==0||Field->SourceData.GetBulkDataSize()<Size){
                Failed++;
                UE_LOG(LogTemp,Error,TEXT("NIAGARA_EXPORT 流れが読めない %s"),*Data.PackageName.ToString());
                continue;
            }
            TSharedRef<FJsonObject> Result=MakeShared<FJsonObject>();
            const auto Three=[&Result](const TCHAR* Name,double X,double Y,double Z){
                Result->SetArrayField(Name,{ MakeShared<FJsonValueNumber>(X),MakeShared<FJsonValueNumber>(Y),MakeShared<FJsonValueNumber>(Z) });
            };
            Three(TEXT("size"),Field->SizeX,Field->SizeY,Field->SizeZ);
            Three(TEXT("min"),Field->Bounds.Min.X,Field->Bounds.Min.Y,Field->Bounds.Min.Z);
            Three(TEXT("max"),Field->Bounds.Max.X,Field->Bounds.Max.Y,Field->Bounds.Max.Z);
            Result->SetBoolField(TEXT("cpu"),Field->bAllowCPUAccess);
            const uint8* Bytes=static_cast<const uint8*>(Field->SourceData.LockReadOnly());
            Result->SetStringField(TEXT("half4"),FBase64::Encode(Bytes,static_cast<uint32>(Size)));
            Field->SourceData.Unlock();
            FString Text;
            FJsonSerializer::Serialize(Result,TJsonWriterFactory<TCHAR,TCondensedJsonPrintPolicy<TCHAR>>::Create(&Text));
            const FString Path=FPaths::Combine(Out,Data.PackageName.ToString().RightChop(1)+TEXT(".flow.json"));
            if(!FFileHelper::SaveStringToFile(Text,*Path,FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM)){ Failed++; }
        }
        UE_LOG(LogTemp,Display,TEXT("NIAGARA_EXPORT 流れ %d 失敗 %d"),Assets.Num(),Failed);
        return Failed;
    }
}
int32 UNiagaraExportCommandlet::Main(const FString& Params){
    FString Out;
    if(!FParse::Value(*Params,TEXT("Out="),Out)){
        UE_LOG(LogTemp,Error,TEXT("NIAGARA_EXPORT -Out= がありません"));
        return 2;
    }
    FString Root=TEXT("/Game"),Only;
    FParse::Value(*Params,TEXT("Root="),Root);
    FParse::Value(*Params,TEXT("Only="),Only);
    IAssetRegistry& Registry=FModuleManager::LoadModuleChecked<FAssetRegistryModule>(TEXT("AssetRegistry")).Get();
    Registry.SearchAllAssets(true);
    FARFilter Filter;
    Filter.ClassPaths.Add(UNiagaraSystem::StaticClass()->GetClassPathName());
    Filter.PackagePaths.Add(*Root);
    Filter.bRecursivePaths=true;
    TArray<FAssetData> Assets;
    Registry.GetAssets(Filter,Assets);
    int32 Failed=Flows(Registry,Out,Root),Done=0;
    for(const FAssetData& Data:Assets){
        const FString Package=Data.PackageName.ToString();
        const FString Path=FPaths::Combine(Out,Package.RightChop(1)+TEXT(".niagara.json"));
        if(!Only.IsEmpty()&&!Package.Contains(Only)){ continue; }
        // 途中で止まったときに、続きから始める。やり直すときはファイルを消す。
        if(FPaths::FileExists(Path)){ continue; }
        UNiagaraSystem* System=Cast<UNiagaraSystem>(Data.GetAsset());
        if(!System){
            Failed++;
            UE_LOG(LogTemp,Error,TEXT("NIAGARA_EXPORT 読めない %s"),*Package);
            continue;
        }
        const double Start=FPlatformTime::Seconds();
        // 計算の文は保存されないので、図から作り直す。
        System->RequestCompile(true);
        System->WaitForCompilationComplete(false,false);
        TSharedRef<FJsonObject> Result=MakeShared<FJsonObject>();
        TArray<TSharedPtr<FJsonValue>> Whole,Emitters;
        for(UNiagaraScript* Item:{System->GetSystemSpawnScript(),System->GetSystemUpdateScript()}){ Whole.Add(Script(Item)); }
        Result->SetArrayField(TEXT("system"),Whole);
        TSharedRef<FJsonObject> Settings=Fields(UNiagaraSystem::StaticClass(),System);
        // 計算の下ごしらえの控えは、上の文と同じ中身なので書かない。
        for(const TCHAR* Name:{TEXT("emitterCompiledData"),TEXT("systemCompiledData"),TEXT("emitterHandles"),TEXT("editorData"),TEXT("editorParameters"),TEXT("exposedParameters")}){ Settings->RemoveField(Name); }
        Result->SetObjectField(TEXT("settings"),Settings);
        Result->SetArrayField(TEXT("user"),Exposed(System->GetExposedParameters()));
        int32 Size=0;
        for(const FNiagaraEmitterHandle& Handle:System->GetEmitterHandles()){
            FVersionedNiagaraEmitterData* Emitter=Handle.GetEmitterData();
            TSharedRef<FJsonObject> One=MakeShared<FJsonObject>();
            One->SetStringField(TEXT("name"),Handle.GetName().ToString());
            One->SetBoolField(TEXT("enabled"),Handle.GetIsEnabled());
            TArray<TSharedPtr<FJsonValue>> Scripts;
            if(Emitter&&Handle.GetIsEnabled()){
                One->SetBoolField(TEXT("gpu"),Emitter->SimTarget==ENiagaraSimTarget::GPUComputeSim);
                One->SetStringField(TEXT("unique"),Handle.GetInstance().Emitter->GetUniqueEmitterName());
                One->SetObjectField(TEXT("settings"),Fields(FVersionedNiagaraEmitterData::StaticStruct(),Emitter));
                TArray<TSharedPtr<FJsonValue>> Renderers,Stages;
                for(const UNiagaraRendererProperties* Item:Emitter->GetRenderers()){ Renderers.Add(Object(Item)); }
                for(const UNiagaraSimulationStageBase* Item:Emitter->GetSimulationStages()){ Stages.Add(Object(Item)); }
                One->SetArrayField(TEXT("renderers"),Renderers);
                One->SetArrayField(TEXT("stages"),Stages);
                TArray<UNiagaraScript*> Used;
                Emitter->GetScripts(Used,true,true);
                for(UNiagaraScript* Item:Used){
                    Scripts.Add(Script(Item));
                    Size+=Item->GetVMExecutableData().LastHlslTranslation.Len()+Item->GetVMExecutableData().LastHlslTranslationGPU.Len();
                }
            }
            if(Handle.GetEmitterMode()==ENiagaraEmitterMode::Stateless&&Handle.GetIsEnabled()){ Light(reinterpret_cast<const UObject*>(Handle.GetStatelessEmitter()),One); }
            One->SetArrayField(TEXT("scripts"),Scripts);
            Emitters.Add(MakeShared<FJsonValueObject>(One));
        }
        Result->SetArrayField(TEXT("emitters"),Emitters);
        FString Text;
        FJsonSerializer::Serialize(Result,TJsonWriterFactory<TCHAR,TCondensedJsonPrintPolicy<TCHAR>>::Create(&Text));
        if(!FFileHelper::SaveStringToFile(Text,*Path,FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM)){
            Failed++;
            UE_LOG(LogTemp,Error,TEXT("NIAGARA_EXPORT 書けない %s"),*Path);
            continue;
        }
        Done++;
        UE_LOG(LogTemp,Display,TEXT("NIAGARA_EXPORT %s 放出元 %d 文 %d 文字 %.1f 秒"),*Package,Emitters.Num(),Size,FPlatformTime::Seconds()-Start);
        if(Done%8==0){ CollectGarbage(RF_NoFlags); }
    }
    UE_LOG(LogTemp,Display,TEXT("NIAGARA_EXPORT_DONE %d 失敗 %d"),Done,Failed);
    return Failed>0?1:0;
}
