#!/bin/bash
# Prints "part<TAB>kt" for every warhead part in GameData/BDNukes/Parts (yield, warheadYield), so the matrix follows the cfgs.
cd "$(dirname "$0")/../../GameData/BDNukes/Parts" || exit 1
for f in */*.cfg; do
  n=$(grep -m1 -E '^\s*name\s*=' "$f" | sed 's/.*=\s*//; s/\s*$//')
  y=$(grep -m1 -E '^\s*(yield|warheadYield)\s*=' "$f" | sed -E 's/^[^=]*=\s*([0-9.eE+-]+).*/\1/')
  [ -n "$y" ] && printf '%s\t%s\n' "$n" "$y"
done
