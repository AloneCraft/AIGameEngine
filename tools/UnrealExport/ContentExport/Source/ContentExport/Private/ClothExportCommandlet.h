#pragma once
#include "Commandlets/Commandlet.h"
#include "ClothExportCommandlet.generated.h"
/**
 * 体（SkeletalMesh）に付いた布を書き出す。使い方: UnrealEditor-Cmd プロジェクト -run=ClothExport -Out=書き出し先 [-Root=/Game]
 * 出力は体ごとに 1 つの .cloth.json で、いちばん細かい見え方（LOD0）の布の並び。座標は体から見た cm、軸は UE のまま。
 */
UCLASS()
class UClothExportCommandlet:public UCommandlet{
    GENERATED_BODY()
public:
    virtual int32 Main(const FString& Params) override;
};
