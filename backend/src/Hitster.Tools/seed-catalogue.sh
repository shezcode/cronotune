#!/bin/sh
# Seeds every committed deck with its reviewed years (spec.md §8.1). seed is idempotent, so re-running this after a
# catalogue change refreshes the decks in place. Runs in the seeder image (Dockerfile next to this file), or from
# backend/ with CATALOGUE=src/Hitster.Tools/catalogue TOOLS="dotnet run --project src/Hitster.Tools --".
set -eu

CATALOGUE="${CATALOGUE:-catalogue}"
TOOLS="${TOOLS:-dotnet Hitster.Tools.dll}"

seed() {
    $TOOLS seed "$CATALOGUE/$1" --playlist "$2" --deck "$3" --region "$4" \
        --corrections "$CATALOGUE/year-corrections.csv"
}

seed HITSTER-Esp.matched.csv      33MIiYhwrNTl9jVNbNYY9f "HITSTER Español"  ES
seed HITSTER-US.matched.csv       3ObfObWIsusCeYMiIotxd1 "HITSTER US"       EN
seed HITSTER-Platinum.matched.csv 6ldZKU8ytXsj33whhAX335 "HITSTER Platinum" EN
