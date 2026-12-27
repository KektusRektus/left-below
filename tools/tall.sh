#!/bin/sh
# The whole test suite (optimised build), in lanes that run at once: more at a time than the processor has fast cores
# makes everything slower. Prints failures and one summary line per part.
cd "$(dirname "$0")/.." || exit 1
dotnet build tests -c Release --nologo -v q 2>&1 | grep -E " error " && exit 1
N="FullyQualifiedName"
# (every test has to be in one part: the numbers are compared at the end)
SUM=$(mktemp)
part() { dotnet test tests -c Release --no-build --nologo --filter "$1" -- xUnit.MaxParallelThreads=${2:-4} 2>&1 | grep -E "\[FAIL\]|Úspěšné!|Neúspěšné!|Passed!|Failed!|No test" | tee -a "$SUM" ; }
# the slow benchmark: its variants do not depend on each other
B="$N~.LocalizationBenchmarkTests."
{ part "$B&(DisplayName~reference|DisplayName~pose-graph)" 1; part "$N~.Tools.WorkTests"; } &
{ part "$B&DisplayName!~reference&DisplayName!~pose-graph" 1; part "$N~.Tools.&$N!~.Tools.WorkTests"; } &
{ part "$N~.Walkers.|$N~.Hazards.|$N~.Payloads."; part "$N~.Sensors.|$N~.Radio.|$N~.Creatures.|$N~.Missions."; } &
{ part "$N~.Locomotion."; } &
{ part "$N~.Editor."; part "$N~.Levels.|$N~.Play."; } &
# the scout's long flights, each on its own
E="$N~.ExplorerTests."
{ part "$E&DisplayName~seed: 12" 1; } &
{ part "$E&DisplayName!~seed: 12" 1; } &
{ part "$N~.PlanFollowsTests|$N~.SiteMapTests|$N~.EndToEndMappingTests" 3; } &
{ part "($N~.Mapping.&$N!~.ExplorerTests.&$N!~.PlanFollowsTests.&$N!~.SiteMapTests.&$N!~.EndToEndMappingTests.)"; } &
{ part "$N~.Localization.&$N!~.LocalizationBenchmarkTests."; } &
{ part "$N!~.Walkers.&$N!~.Locomotion.&$N!~.Hazards.&$N!~.Payloads.&$N!~.Editor.&$N!~.Sensors.&$N!~.Radio.&$N!~.Levels.&$N!~.Creatures.&$N!~.Missions.&$N!~.Localization.&$N!~.Mapping.&$N!~.Play.&$N!~.Performance.&$N!~.Tools."; } &
wait
# speed is measured with nothing else running
part "$N~.Performance."
ran=$(grep -oE "(Celkem|Total): +[0-9]+" "$SUM" | awk '{n += $2} END {print n + 0}')
all=$(dotnet test tests -c Release --no-build --list-tests 2>/dev/null | grep -c "^ *LeftBelow\.Tests\.")
rm -f "$SUM"
if [ "$ran" = "$all" ]; then echo "all $all tests were run"; else echo "NOT ALL TESTS WERE RUN: $ran of $all"; fi
