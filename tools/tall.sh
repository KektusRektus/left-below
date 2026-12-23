#!/bin/sh
# The whole test suite in parts at once (one build first). Prints failures and one summary line per part.
cd "$(dirname "$0")/.." || exit 1
dotnet build tests --nologo -v q 2>&1 | grep -E " error " && exit 1
N="FullyQualifiedName"
part() { dotnet test tests --no-build --nologo --filter "$1" 2>&1 | grep -E "\[FAIL\]|Úspěšné!|Neúspěšné!|Passed!|Failed!|No test" ; }
part "$N~.Walkers." &
part "$N~.Locomotion.|$N~.Hazards.|$N~.Payloads.|$N~.Editor." &
part "$N~.Sensors.|$N~.Radio.|$N~.Creatures.|$N~.Missions." &
part "$N~.Levels.|$N~.Play." &
part "$N~.Mapping.|$N~.PoseGraphTests|$N~.StanceFloorTests|$N~.SpinScanTests|$N~.LoopClosure" &
# the slow benchmark: its variants do not depend on each other
B="$N~.LocalizationBenchmarkTests."
part "$B&(DisplayName~reference|DisplayName~spin-scan)" &
part "$B&(DisplayName~stance-floor|DisplayName~pose-graph)" &
part "$B&DisplayName!~reference&DisplayName!~spin-scan&DisplayName!~stance-floor&DisplayName!~pose-graph" &
part "$N!~.Walkers.&$N!~.Locomotion.&$N!~.Hazards.&$N!~.Payloads.&$N!~.Editor.&$N!~.Sensors.&$N!~.Radio.&$N!~.Levels.&$N!~.Creatures.&$N!~.Missions.&$N!~.Localization.&$N!~.Mapping.&$N!~.Play.&$N!~.Performance." &
wait
# speed is measured with nothing else running
part "$N~.Performance."
