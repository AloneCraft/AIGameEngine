using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AIGameEngine.UnityEditorTools {
    public static class ExportHumanoidAvatar {
        [Serializable]
        private sealed class Companion {
            public int version=1;
            public string avatarName;
            public Bone[] bones;
            public RestBone[] reference;

            public Companion(Avatar avatar){
                avatarName=avatar.name;
                var description=avatar.humanDescription;
                bones=Array.ConvertAll(description.human,bone=>new Bone(bone));
                reference=Array.ConvertAll(description.skeleton,bone=>new RestBone(bone));
            }
        }

        [Serializable]
        private sealed class Bone {
            public string humanName;
            public string boneName;
            public bool useDefaultLimits;
            public Vector3 min;
            public Vector3 max;
            public Vector3 center;
            public float axisLength;

            public Bone(HumanBone bone){
                humanName=bone.humanName;
                boneName=bone.boneName;
                useDefaultLimits=bone.limit.useDefaultValues;
                min=bone.limit.min;
                max=bone.limit.max;
                center=bone.limit.center;
                axisLength=bone.limit.axisLength;
            }
        }

        [Serializable]
        private sealed class RestBone {
            public string name;
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 scale;

            public RestBone(SkeletonBone bone){
                name=bone.name;
                position=bone.position;
                rotation=bone.rotation;
                scale=bone.scale;
            }
        }

        [MenuItem("Assets/AIGameEngine/Export Humanoid Avatar…",true)]
        private static bool CanExport()=>GetAvatar() is Avatar avatar&&avatar.isValid&&avatar.isHuman;

        [MenuItem("Assets/AIGameEngine/Export Humanoid Avatar…")]
        private static void ChooseModel(){
            var avatar=GetAvatar();
            if(avatar==null){return;}
            var modelPath=EditorUtility.OpenFilePanelWithFilters("Unity Avatar に対応する glTF を選択",string.Empty,
                new[]{"glTF","glb,gltf"});
            if(!string.IsNullOrEmpty(modelPath)){
                var companion=Write(avatar,modelPath);
                Debug.Log("AIGameEngine Unity Avatar: "+companion);
            }
        }

        private static Avatar GetAvatar()=>Selection.activeObject as Avatar??
            (Selection.activeObject as GameObject)?.GetComponentInChildren<Animator>(true)?.avatar;

        public static string Write(Avatar avatar,string modelPath){
            if(avatar==null||!avatar.isValid||!avatar.isHuman){
                throw new ArgumentException("有効な Unity Humanoid Avatar を選択してください。",nameof(avatar));
            }
            modelPath=Path.GetFullPath(modelPath);
            var extension=Path.GetExtension(modelPath);
            if(!extension.Equals(".glb",StringComparison.OrdinalIgnoreCase)&&!extension.Equals(".gltf",StringComparison.OrdinalIgnoreCase)){
                throw new ArgumentException("対応する GLB または glTF を指定してください。",nameof(modelPath));
            }
            if(!File.Exists(modelPath)){throw new FileNotFoundException("対応する glTF がありません。",modelPath);}
            var description=new Companion(avatar);
            if(description.bones==null||description.bones.Length==0){
                throw new InvalidDataException("Unity Avatar の人型ボーン対応が空です。");
            }
            var output=modelPath+".unity-avatar.json";
            var pending=output+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(pending,JsonUtility.ToJson(description,true),new UTF8Encoding(false));
                if(File.Exists(output)){File.Replace(pending,output,null);}
                else{File.Move(pending,output);}
                return output;
            }finally{File.Delete(pending);}
        }
    }
}
