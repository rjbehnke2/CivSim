#!/bin/zsh
# Build Kleio under another name (its own settings; saves beside the report) and play it by itself for a while. Exit 0 if
# nothing threw, stalled, drew a frame over the limit or kept memory; the report says what did. DESIGN.md 6.36.
#   tools/soak.sh [minutes (10)] [seed (1)] [more player arguments, e.g. -kleioSoakSave <save.json> -kleioSoakFrame 250]
# UNITY: the editor's executable. SOAK_NO_BUILD=1 plays the last build again.
set -u
root=${0:A:h:h}; minutes=${1:-10}; seed=${2:-1}; shift $(( $# < 2 ? $# : 2 ))
version=$(sed -n 's/^m_EditorVersion: //p' $root/UnityProject/ProjectSettings/ProjectVersion.txt)
unity=${UNITY:-/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/MacOS/Unity}
out=$root/Builds/soak; mkdir -p $out
if [[ -z ${SOAK_NO_BUILD:-} ]]; then
  echo "building..."
  $unity -batchmode -nographics -quit -projectPath $root/UnityProject -executeMethod CivSim.Editor.KleioBuild.BuildMac \
    -kleioOut $out -kleioName KleioSoak -logFile $out/build.log > /dev/null 2>&1 || { echo "the build failed: $out/build.log"; exit 1; }
fi
report=$out/soak-$(date +%Y%m%d-%H%M%S).txt
echo "playing for about $minutes minutes, no window: $report"
$out/Kleio.app/Contents/MacOS/KleioSoak -batchmode -kleioSoak $report -kleioSoakMinutes $minutes -kleioSoakSeed $seed -logFile ${report:r}.log "$@" > /dev/null 2>&1
code=$?
grep -v '^did' $report || echo "no report: the player died; see ${report:r}.log"
exit $code
