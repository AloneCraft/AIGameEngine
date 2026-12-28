#include "ClothExportCommandlet.h"
#include "AnimationRuntime.h"
#include "AssetRegistry/AssetRegistryModule.h"
#include "ClothConfigBase.h"
#include "ClothingAsset.h"
#include "Engine/SkeletalMesh.h"
#include "JsonObjectConverter.h"
#include "Misc/FileHelper.h"
#include "Misc/Parse.h"
#include "Misc/Paths.h"
#include "Modules/ModuleManager.h"
#include "PhysicsEngine/PhysicsAsset.h"
#include "PhysicsEngine/SkeletalBodySetup.h"
#include "Rendering/SkeletalMeshLODRenderData.h"
#include "Rendering/SkeletalMeshRenderData.h"
#include "Serialization/JsonSerializer.h"
#include "Serialization/JsonWriter.h"
namespace{
    using FNumbers=TArray<TSharedPtr<FJsonValue>>;
    void Add(FNumbers& Result,const double Value){ Result.Add(MakeShared<FJsonValueNumber>(Value)); }
    void Add(FNumbers& Result,const FVector3f& Value){
        Add(Result,Value.X);
        Add(Result,Value.Y);
        Add(Result,Value.Z);
    }
    void Add(FNumbers& Result,const FVector& Value){ Add(Result,FVector3f(Value)); }
    FNumbers Of(const FVector& Value){
        FNumbers Result;
        Add(Result,Value);
        return Result;
    }
    /** 物理の形。骨から見た置き方を、体を作ったときの姿勢で、体から見た置き方に直す。 */
    FNumbers Shapes(const UPhysicsAsset* Asset,const FReferenceSkeleton& Skeleton,const TArray<FTransform>& Pose,int32& Skipped){
        FNumbers Result;
        if(!Asset){ return Result; }
        for(const USkeletalBodySetup* Body:Asset->SkeletalBodySetups){
            if(!Body){ continue; }
            const int32 Bone=Skeleton.FindBoneIndex(Body->BoneName);
            if(Bone==INDEX_NONE){ continue; }
            const auto Put=[&](const TCHAR* Kind,const FTransform& Local){
                const FTransform Whole=Local*Pose[Bone];
                TSharedRef<FJsonObject> One=MakeShared<FJsonObject>();
                One->SetStringField(TEXT("Bone"),Body->BoneName.ToString());
                One->SetStringField(TEXT("Kind"),Kind);
                One->SetArrayField(TEXT("Place"),Of(Whole.GetLocation()));
                const FQuat Turn=Whole.GetRotation();
                FNumbers Parts=Of(FVector(Turn.X,Turn.Y,Turn.Z));
                Add(Parts,Turn.W);
                One->SetArrayField(TEXT("Turn"),Parts);
                Result.Add(MakeShared<FJsonValueObject>(One));
                return One;
            };
            const auto Rod=[&](const FTransform& Local,const double First,const double Second,const double Length){
                const TSharedRef<FJsonObject> One=Put(TEXT("Rod"),Local);
                One->SetNumberField(TEXT("Top"),First);
                One->SetNumberField(TEXT("Bottom"),Second);
                One->SetNumberField(TEXT("Length"),Length);
            };
            const FKAggregateGeom& Geometry=Body->AggGeom;
            for(const FKSphereElem& Item:Geometry.SphereElems){ Rod(Item.GetTransform(),Item.Radius,Item.Radius,0.0); }
            for(const FKSphylElem& Item:Geometry.SphylElems){ Rod(Item.GetTransform(),Item.Radius,Item.Radius,Item.Length); }
            for(const FKTaperedCapsuleElem& Item:Geometry.TaperedCapsuleElems){ Rod(Item.GetTransform(),Item.Radius0,Item.Radius1,Item.Length); }
            for(const FKBoxElem& Item:Geometry.BoxElems){ Put(TEXT("Box"),Item.GetTransform())->SetArrayField(TEXT("Half"),Of(FVector(Item.X,Item.Y,Item.Z)*0.5)); }
            Skipped+=Geometry.ConvexElems.Num();
        }
        return Result;
    }
    /** 布になる区分の、見せる形。 */
    TSharedPtr<FJsonValue> Section(const FSkeletalMeshLODRenderData& Level,const FSkelMeshRenderSection& Section){
        TSharedRef<FJsonObject> Result=MakeShared<FJsonObject>();
        FNumbers Positions,Normals,Tangents,Uvs,Indices;
        const FStaticMeshVertexBuffer& Surface=Level.StaticVertexBuffers.StaticMeshVertexBuffer;
        for(uint32 Index=Section.BaseVertexIndex;Index<Section.BaseVertexIndex+Section.NumVertices;Index++){
            Add(Positions,Level.StaticVertexBuffers.PositionVertexBuffer.VertexPosition(Index));
            const FVector4f Normal=Surface.VertexTangentZ(Index);
            Add(Normals,FVector3f(Normal));
            Add(Tangents,FVector3f(Surface.VertexTangentX(Index)));
            Add(Tangents,Normal.W);
            const FVector2f Uv=Surface.GetVertexUV(Index,0);
            Add(Uvs,Uv.X);
            Add(Uvs,Uv.Y);
        }
        const FRawStaticIndexBuffer16or32Interface* Buffer=Level.MultiSizeIndexContainer.GetIndexBuffer();
        for(uint32 Index=Section.BaseIndex;Index<Section.BaseIndex+Section.NumTriangles*3;Index++){ Add(Indices,Buffer->Get(Index)-Section.BaseVertexIndex); }
        Result->SetNumberField(TEXT("Material"),Section.MaterialIndex);
        Result->SetArrayField(TEXT("Positions"),Positions);
        Result->SetArrayField(TEXT("Normals"),Normals);
        Result->SetArrayField(TEXT("Tangents"),Tangents);
        Result->SetArrayField(TEXT("Uvs"),Uvs);
        Result->SetArrayField(TEXT("Indices"),Indices);
        return MakeShared<FJsonValueObject>(Result);
    }
    TSharedRef<FJsonObject> Garment(const UClothingAssetCommon* Asset,const FClothLODDataCommon& Level,const FReferenceSkeleton& Skeleton,const TArray<FTransform>& Pose){
        TSharedRef<FJsonObject> Result=MakeShared<FJsonObject>();
        const FClothPhysicalMeshData& Mesh=Level.PhysicalMeshData;
        Result->SetStringField(TEXT("Name"),Asset->GetName());
        FNumbers Bones,Positions,Normals,Triangles,Joints,Weights,Fixed;
        for(const FName& Name:Asset->UsedBoneNames){ Bones.Add(MakeShared<FJsonValueString>(Name.ToString())); }
        for(const FVector3f& Point:Mesh.Vertices){ Add(Positions,Point); }
        for(const FVector3f& Normal:Mesh.Normals){ Add(Normals,Normal); }
        for(const uint32 Point:Mesh.Indices){ Add(Triangles,Point); }
        for(const FClothVertBoneData& Bone:Mesh.BoneData){
            FNumbers Which,HowMuch;
            for(int32 Index=0;Index<Bone.NumInfluences;Index++){
                Add(Which,Bone.BoneIndices[Index]);
                Add(HowMuch,Bone.BoneWeights[Index]);
            }
            Joints.Add(MakeShared<FJsonValueArray>(Which));
            Weights.Add(MakeShared<FJsonValueArray>(HowMuch));
        }
        for(const float Mass:Mesh.InverseMasses){ Add(Fixed,Mass==0.0f?1:0); }
        Result->SetArrayField(TEXT("Bones"),Bones);
        Result->SetNumberField(TEXT("Reference"),Asset->ReferenceBoneIndex);
        if(Asset->UsedBoneIndices.Num()>0&&Skeleton.IsValidIndex(Asset->ReferenceBoneIndex)){ Result->SetStringField(TEXT("ReferenceBone"),Skeleton.GetBoneName(Asset->ReferenceBoneIndex).ToString()); }
        Result->SetArrayField(TEXT("Positions"),Positions);
        Result->SetArrayField(TEXT("Normals"),Normals);
        Result->SetArrayField(TEXT("Triangles"),Triangles);
        Result->SetArrayField(TEXT("Joints"),Joints);
        Result->SetArrayField(TEXT("Weights"),Weights);
        Result->SetArrayField(TEXT("Fixed"),Fixed);
        TSharedRef<FJsonObject> Maps=MakeShared<FJsonObject>();
        for(const TPair<uint32,FPointWeightMap>& Map:Mesh.WeightMaps){
            FNumbers Values;
            for(const float Value:Map.Value.Values){ Add(Values,Value); }
            if(Values.Num()>0){ Maps->SetArrayField(FString::FromInt(Map.Key),Values); }
        }
        Result->SetObjectField(TEXT("Maps"),Maps);
        TSharedRef<FJsonObject> Settings=MakeShared<FJsonObject>();
        for(const auto& Pair:Asset->ClothConfigs){
            if(!Pair.Value){ continue; }
            TSharedRef<FJsonObject> One=MakeShared<FJsonObject>();
            FJsonObjectConverter::UStructToJsonObject(Pair.Value->GetClass(),Pair.Value.Get(),One,0,0);
            Settings->SetObjectField(Pair.Value->GetClass()->GetName(),One);
        }
        Result->SetObjectField(TEXT("Settings"),Settings);
        int32 Skipped=0;
        Result->SetArrayField(TEXT("Shapes"),Shapes(Asset->PhysicsAsset,Skeleton,Pose,Skipped));
        Result->SetNumberField(TEXT("Convex"),Skipped);
        return Result;
    }
}
namespace{
    bool Save(const FNumbers& Rows,const FString& Path){
        FString Text;
        FJsonSerializer::Serialize(Rows,TJsonWriterFactory<TCHAR,TCondensedJsonPrintPolicy<TCHAR>>::Create(&Text));
        return FFileHelper::SaveStringToFile(Text,*Path,FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM);
    }
    /** 描かない印の付いた区分。布の計算だけに使う形などで、書き出した .glb には入ってしまう。 */
    FNumbers HiddenSections(const FSkeletalMeshRenderData* Render){
        FNumbers Rows;
        if(!Render||Render->LODRenderData.Num()==0){ return Rows; }
        FNumbers Hidden;
        for(const FSkelMeshRenderSection& One:Render->LODRenderData[0].RenderSections){
            if(One.bDisabled){ Hidden.Add(Section(Render->LODRenderData[0],One)); }
        }
        if(Hidden.Num()==0){ return Rows; }
        TSharedRef<FJsonObject> Group=MakeShared<FJsonObject>();
        Group->SetArrayField(TEXT("Sections"),Hidden);
        Rows.Add(MakeShared<FJsonValueObject>(Group));
        return Rows;
    }
}
int32 UClothExportCommandlet::Main(const FString& Params){
    FString Out;
    if(!FParse::Value(*Params,TEXT("Out="),Out)){
        UE_LOG(LogTemp,Error,TEXT("CLOTH_EXPORT -Out= がありません"));
        return 2;
    }
    FString Root=TEXT("/Game");
    FParse::Value(*Params,TEXT("Root="),Root);
    IAssetRegistry& Registry=FModuleManager::LoadModuleChecked<FAssetRegistryModule>(TEXT("AssetRegistry")).Get();
    Registry.SearchAllAssets(true);
    FARFilter Filter;
    Filter.ClassPaths.Add(USkeletalMesh::StaticClass()->GetClassPathName());
    Filter.PackagePaths.Add(*Root);
    Filter.bRecursivePaths=true;
    TArray<FAssetData> Assets;
    Registry.GetAssets(Filter,Assets);
    int32 Written=0;
    int32 Failed=0;
    for(const FAssetData& Data:Assets){
        USkeletalMesh* Mesh=Cast<USkeletalMesh>(Data.GetAsset());
        if(!Mesh){
            Failed++;
            UE_LOG(LogTemp,Error,TEXT("CLOTH_EXPORT 読めない %s"),*Data.PackageName.ToString());
            continue;
        }
        const FNumbers Hidden=HiddenSections(Mesh->GetResourceForRendering());
        if(Hidden.Num()>0){
            const FString Path=FPaths::Combine(Out,Data.PackageName.ToString().RightChop(1)+TEXT(".hidden.json"));
            if(!Save(Hidden,Path)){
                Failed++;
                UE_LOG(LogTemp,Error,TEXT("CLOTH_EXPORT 書けない %s"),*Path);
            }
            UE_LOG(LogTemp,Display,TEXT("CLOTH_EXPORT %s 描かない区分あり"),*Data.PackageName.ToString());
        }
        if(Mesh->GetMeshClothingAssets().Num()==0){ continue; }
        TArray<ClothingAssetUtils::FClothingAssetMeshBinding> Bindings;
        ClothingAssetUtils::GetAllLodMeshClothingAssetBindings(Mesh,Bindings,0);
        const FSkeletalMeshRenderData* Render=Mesh->GetResourceForRendering();
        if(Bindings.Num()==0){
            UE_LOG(LogTemp,Display,TEXT("CLOTH_EXPORT 布を使う区分が無い %s"),*Data.PackageName.ToString());
            continue;
        }
        if(!Render||Render->LODRenderData.Num()==0){
            Failed++;
            UE_LOG(LogTemp,Error,TEXT("CLOTH_EXPORT 見せる形が無い %s"),*Data.PackageName.ToString());
            continue;
        }
        const FReferenceSkeleton& Skeleton=Mesh->GetRefSkeleton();
        TArray<FTransform> Pose;
        FAnimationRuntime::FillUpComponentSpaceTransforms(Skeleton,Skeleton.GetRefBonePose(),Pose);
        // 1 つの布を 2 つ以上の区分で使うときは、計算を 1 回にまとめる。
        TMap<const UClothingAssetBase*,TSharedRef<FJsonObject>> Made;
        TMap<const UClothingAssetBase*,FNumbers> Sections;
        int32 Points=0;
        for(const ClothingAssetUtils::FClothingAssetMeshBinding& Binding:Bindings){
            const UClothingAssetCommon* Asset=Cast<UClothingAssetCommon>(Binding.Asset);
            if(!Asset||!Asset->LodData.IsValidIndex(Binding.AssetInternalLodIndex)||!Render->LODRenderData[0].RenderSections.IsValidIndex(Binding.SectionIndex)){
                Failed++;
                UE_LOG(LogTemp,Error,TEXT("CLOTH_EXPORT 布の割り当てが読めない %s 区分 %d"),*Data.PackageName.ToString(),Binding.SectionIndex);
                continue;
            }
            const FClothLODDataCommon& Level=Asset->LodData[Binding.AssetInternalLodIndex];
            if(!Made.Contains(Asset)){
                Made.Add(Asset,Garment(Asset,Level,Skeleton,Pose));
                Points+=Level.PhysicalMeshData.Vertices.Num();
            }
            Sections.FindOrAdd(Asset).Add(Section(Render->LODRenderData[0],Render->LODRenderData[0].RenderSections[Binding.SectionIndex]));
        }
        FNumbers Garments;
        for(const TPair<const UClothingAssetBase*,TSharedRef<FJsonObject>>& Pair:Made){
            Pair.Value->SetArrayField(TEXT("Sections"),Sections[Pair.Key]);
            Garments.Add(MakeShared<FJsonValueObject>(Pair.Value));
        }
        const FString Path=FPaths::Combine(Out,Data.PackageName.ToString().RightChop(1)+TEXT(".cloth.json"));
        if(!Save(Garments,Path)){
            Failed++;
            UE_LOG(LogTemp,Error,TEXT("CLOTH_EXPORT 書けない %s"),*Path);
            continue;
        }
        Written++;
        UE_LOG(LogTemp,Display,TEXT("CLOTH_EXPORT %s 布 %d 点 %d"),*Data.PackageName.ToString(),Garments.Num(),Points);
    }
    UE_LOG(LogTemp,Display,TEXT("CLOTH_EXPORT_DONE %d 失敗 %d"),Written,Failed);
    return Failed>0?1:0;
}
