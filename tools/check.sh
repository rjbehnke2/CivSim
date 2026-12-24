#!/bin/zsh
# Every automatic test, one command (DESIGN.md 6.40). Exit 0 if all pass.
#   tools/check.sh          everything: about 6 minutes side by side, then the soak alone (its timings need a quiet machine)
#   tools/check.sh quick    the core's checks, a short fuzz and the viewer in the default skin
# SOAK_MINUTES (6; 0 leaves the soak out). Logs and the summary: Builds/qa/check/
set -u
root=${0:A:h:h}; mode=${1:-all}; out=$root/Builds/qa/check; lanes=$root/Builds/qa/lanes
dotnet=$(command -v dotnet || echo ~/.dotnet/dotnet)
version=$(sed -n 's/^m_EditorVersion: //p' $root/UnityProject/ProjectSettings/ProjectVersion.txt)
unity=${UNITY:-/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/MacOS/Unity}
mkdir -p $out $lanes; rm -f $out/*.result(N)

run() { # name, command...: its log, its time, its verdict
  local name=$1 start=$SECONDS; shift
  "$@" > $out/$name.log 2>&1; local code=$?
  echo "$([[ $code == 0 ]] && echo PASS || echo FAIL) $name ($((SECONDS - start)) s)" | tee $out/$name.result
  return $code
}
viewer() { # skin, checkout. Unity locks a project, so the skins side by side need a copy each (a clone: no space, a second)
  local skin=$1 at=$2
  if [[ $at != $root ]]; then
    rm -rf $at; mkdir -p $at
    for d in Core data docs UnityProject; do [[ -e $root/$d ]] && cp -Rc $root/$d $at/; done
    rm -rf $at/UnityProject/Temp
  fi
  $unity -batchmode -nographics -projectPath $at/UnityProject -executeMethod CivSim.Editor.ViewerCheck.RunBatch -kleioSkin $skin -logFile $out/viewer-$skin.unity.log
  local code=$?; grep -E 'check FAILED|error CS|Viewer check' $out/viewer-$skin.unity.log; return $code
}
core() { cd $root/Core.Tests && $dotnet run -c Release --no-build; }
fuzz() { $dotnet run -c Release --no-build --project $root/Sim.Cli -- fuzz --seeds 3 --years 100 --threads 1; }
nunit() { $dotnet test $root/Core.Tests.NUnit -c Release --no-build; }

$dotnet build $root/Core.Tests -c Release > $out/build.log 2>&1 && $dotnet build $root/Core.Tests.NUnit -c Release >> $out/build.log 2>&1 && $dotnet build $root/Sim.Cli -c Release >> $out/build.log 2>&1 || { echo "FAIL the core does not build: $out/build.log"; exit 1; }
if [[ $mode != quick ]]; then # copies first: a clone of a project Unity has open is not whole
  run viewer-night viewer night $lanes/night & sleep 8
  run viewer-vase viewer vase $lanes/vase & sleep 8
fi
run viewer-atlas viewer atlas $root &
( run core core ) &
( run fuzz fuzz; [[ $mode != quick ]] && run nunit nunit ) &
wait
if [[ $mode != quick && ${SOAK_MINUTES:-6} != 0 ]]; then run soak $root/tools/soak.sh ${SOAK_MINUTES:-6} 1; fi
echo "---"; cat $out/*.result; grep -hE 'check FAILED|^FAIL' $out/*.log | sort -u | head -20
! grep -q FAIL $out/*.result
