using UnityEditor;

namespace PartyWorld.EditorTools
{
    /// <summary>
    /// Blender 에서 만든 캐릭터 부위 메시(tools/blender/make_character.py → Resources/Characters/*.fbx) 가져오기 설정.
    /// 메시만 쓴다: 재질·애니메이션·카메라·조명은 가져오지 않는다 (재질과 움직임은 CharacterRig 가 코드로 만든다).
    /// </summary>
    public class CharacterModelImport : AssetPostprocessor
    {
        const string Folder = "Assets/Resources/Characters/";

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var m = (ModelImporter)assetImporter;
            m.globalScale = 1f;
            m.useFileScale = true;
            m.bakeAxisConversion = true;
            m.importCameras = false;
            m.importLights = false;
            m.importVisibility = false;
            m.importAnimation = false;
            m.animationType = ModelImporterAnimationType.None;
            m.materialImportMode = ModelImporterMaterialImportMode.None;
            m.importNormals = ModelImporterNormals.Import;
            m.meshCompression = ModelImporterMeshCompression.Off;
            m.isReadable = false;
            m.addCollider = false;
        }
    }
}
