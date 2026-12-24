"""UE のプロジェクトにある素材の一覧と、Blueprint・マップの中身を文字で書き出す。

UE のエディターでしか読めないため Python で書く。プロジェクトの素材は変えない。
使い方: UnrealEditor-Cmd <uproject> -run=pythonscript -script=<このファイルの絶対パス>
環境変数 AIGE_UNREAL_OUT に書き出し先のフォルダーを指定する。
"""
import collections
import json
import os

import unreal

OUT = os.environ["AIGE_UNREAL_OUT"]
os.makedirs(OUT, exist_ok=True)
registry = unreal.AssetRegistryHelpers.get_asset_registry()
registry.search_all_assets(True)
rows = []
for data in registry.get_assets_by_path("/Game", recursive=True):
    row = {"package": str(data.package_name), "name": str(data.asset_name), "class": str(data.asset_class_path.asset_name)}
    options = unreal.AssetRegistryDependencyOptions(include_soft_package_references=True, include_hard_package_references=True,
                                                    include_searchable_names=False, include_soft_management_references=False, include_hard_management_references=False)
    row["uses"] = sorted(str(name) for name in (registry.get_dependencies(data.package_name, options) or []))
    rows.append(row)
with open(os.path.join(OUT, "assets.json"), "w", encoding="utf-8") as file:
    json.dump(rows, file, ensure_ascii=False, indent=0)
print("AIGE_COUNT", json.dumps(collections.Counter(row["class"] for row in rows)))
