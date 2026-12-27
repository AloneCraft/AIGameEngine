#pragma once
#include "Commandlets/Commandlet.h"
#include "GroomExportCommandlet.generated.h"
/**
 * GroomAsset の毛筋を書き出す。使い方: UnrealEditor-Cmd プロジェクト -run=GroomExport -Out=書き出し先 [-Root=/Game]
 * 形: 「CGRM」、版（2）、束の数。束ごとに、材質の場所の長さと文字（UTF-8）、物理で揺れるか（1 バイト）、毛の数、毛ごとの点の数、点ごとの位置（cm、UE の軸）と半径（cm）。数はすべてリトルエンディアン。
 */
UCLASS()
class UGroomExportCommandlet:public UCommandlet{
    GENERATED_BODY()
public:
    virtual int32 Main(const FString& Params) override;
};
