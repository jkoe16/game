"""서버 빌드 복사본에 시험 DLL 을 넣고, 켜질 때 CiTestRunner.Boot 가 불리게 등록한다.
사용: install-runner.py <PartyWorldServer_Data 폴더> <DLL 들...>"""
import json
import pathlib
import shutil
import sys

data = pathlib.Path(sys.argv[1])
scripting_path = data / "ScriptingAssemblies.json"
scripting = json.loads(scripting_path.read_text())
for dll in map(pathlib.Path, sys.argv[2:]):
    shutil.copy(dll, data / "Managed" / dll.name)
    if dll.name not in scripting["names"]:
        scripting["names"].append(dll.name)
        scripting["types"].append(16)  # 16 = 사용자 어셈블리
scripting_path.write_text(json.dumps(scripting))

boot_path = data / "RuntimeInitializeOnLoads.json"
boot = json.loads(boot_path.read_text())
boot["root"].append({
    "assemblyName": "PartyWorld.Tests", "nameSpace": "PartyWorld.Ci", "className": "CiTestRunner",
    "methodName": "Boot", "loadTypes": 0, "isUnityClass": False,  # 0 = AfterSceneLoad
})
boot_path.write_text(json.dumps(boot))
