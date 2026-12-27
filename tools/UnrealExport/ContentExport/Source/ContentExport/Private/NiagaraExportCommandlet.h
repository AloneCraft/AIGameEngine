#pragma once
#include "Commandlets/Commandlet.h"
#include "NiagaraExportCommandlet.generated.h"
/**
 * 粒子の素材（NiagaraSystem）の図を、UE が計算の文（HLSL）に直した物と、その入力の並びを書き出す。
 * 使い方: UnrealEditor-Cmd プロジェクト -run=NiagaraExport -Out=書き出し先 [-Root=/Game] [-Only=名前の一部]
 * 素材ごとに <Out>/Game/…/名前.niagara.json を書く。中身は UE の構造体の項目そのまま（FNiagaraVMExecutableData と、使う値の入れ物）。
 */
UCLASS()
class UNiagaraExportCommandlet:public UCommandlet{
    GENERATED_BODY()
public:
    virtual int32 Main(const FString& Params) override;
};
