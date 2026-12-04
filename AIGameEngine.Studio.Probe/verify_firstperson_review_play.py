"""Play the three scenes emitted by --firstperson-course-review-ui on Windows."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("game", type=Path, help="isolated FirstPerson Course project")
    parser.add_argument("evidence", type=Path, help="directory containing the three reviewed scenes")
    parser.add_argument("--input", required=True, help="runtime input reaching both checkpoints")
    parser.add_argument("--frames", type=int, required=True)
    args = parser.parse_args()
    game, evidence = args.game.resolve(), args.evidence.resolve()
    project = game / "FirstPerson Course.csproj"
    scene = game / "Scenes/Lvl_FirstPerson.json"
    observer = game / "Gameplay/ReviewPlayObserver.cs"
    original = scene.read_bytes()
    restored = (evidence / "restored.scene.json").read_bytes()
    if original.decode("utf-8-sig").splitlines() != restored.decode("utf-8-sig").splitlines():
        raise ValueError("Run in an isolated copy of the same restored course")
    source = (game / "Gameplay/CheckpointCourse.cs").read_text(encoding="utf-8-sig")
    namespace = next(line[10:-1] for line in source.splitlines() if line.startswith("namespace "))
    with tempfile.TemporaryDirectory(dir=evidence) as tmp:
        with observer.open("x", encoding="utf-8") as writer:
            writer.write("""using CSharpGameEngine.Entities;
namespace NAMESPACE;
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(OperateCourseExit))]
internal struct ReviewPlayObserver:ISystem {
    private int PreviousMask;
    public void Update(in CourseExit Exit,in Parent<CheckpointCourse> Parent,ref State State){
        if(!State.World.TryGetComponent(Parent.Entity,out CheckpointCourse Course)||PreviousMask==Course.CollectedMask){return;}
        PreviousMask=Course.CollectedMask;
        var PathName=Environment.GetEnvironmentVariable("COURSE_REVIEW_OBSERVATIONS");
        if(PathName!=null){File.AppendAllText(PathName,$"{Course.Count} {Course.RequiredCount} {Exit.Raised}\\n");}
    }
}
""".replace("NAMESPACE", namespace))
        try:
            for case, required in (("ai-applied", 1), ("mcp-applied", 1), ("restored", 2)):
                text = (evidence / (case + ".scene.json")).read_bytes()
                scene.write_bytes(text)
                env = dict(os.environ, DOTNET_PROCESSOR_COUNT="2", MSBUILDDISABLENODEREUSE="1",
                           CGE_GAME_SAVE_DIRECTORY=str(Path(tmp) / case),
                           CGE_AUTOMATION_FRAMES=str(args.frames), CGE_AUTOMATION_INPUT=args.input,
                           CGE_AUTOMATION_REPORT=str(evidence / (case + "-runtime.json")),
                           CGE_D3D12_DEBUG_LAYER="1", CGE_GRAPHICS_ADAPTER="hardware")
                observations = Path(tmp) / (case + ".txt")
                env["COURSE_REVIEW_OBSERVATIONS"] = str(observations)
                subprocess.run(["dotnet", "build", str(project), "-m:1",
                                "-p:NuGetAudit=false", "-v:q"], cwd=game, env=env, check=True)
                assembly = game / "bin/Debug/net10.0-windows10.0.19041/win-x64/FirstPerson Course.dll"
                subprocess.run(["dotnet", str(assembly)], cwd=assembly.parent, env=env, check=True, timeout=120)
                report = json.loads(Path(env["CGE_AUTOMATION_REPORT"]).read_text(encoding="utf-8-sig"))
                rows = observations.read_text().splitlines() if observations.exists() else []
                expected = [f"1 {required} {required == 1}", f"2 {required} True"]
                if rows != expected or report["frames"] != args.frames or report["d3d12Errors"] != 0 or report["isWarp"]:
                    positions = report["focusPositions"]
                    raise RuntimeError(f"{case}: expected {expected}, observed {rows}, movement {positions[0]} -> {positions[-1]}")
                (evidence / (case + "-door.txt")).write_text("\n".join(rows) + "\n", encoding="utf-8")
                print(case, rows, flush=True)
        finally:
            scene.write_bytes(original)
            observer.unlink()


if __name__ == "__main__":
    sys.exit(main())
