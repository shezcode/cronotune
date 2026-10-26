#!/bin/sh
# Seeds every committed deck with its reviewed years (spec.md §8.1). seed is idempotent, so re-running this after a
# catalogue change refreshes the decks in place. Runs in the seeder image (Dockerfile next to this file), or from
# backend/ with CATALOGUE=src/Cronotune.Tools/catalogue TOOLS="dotnet run --project src/Cronotune.Tools --".
set -eu

CATALOGUE="${CATALOGUE:-catalogue}"
TOOLS="${TOOLS:-dotnet Cronotune.Tools.dll}"

seed() {
    $TOOLS seed "$CATALOGUE/$1" --playlist "$2" --deck "$3" --region "$4" \
        --corrections "$CATALOGUE/year-corrections.csv"
}

seed Cronotune-Esp.matched.csv      33MIiYhwrNTl9jVNbNYY9f "Cronotune Español"  ES
seed Cronotune-US.matched.csv       3ObfObWIsusCeYMiIotxd1 "Cronotune US"       EN
seed Cronotune-Platinum.matched.csv 6ldZKU8ytXsj33whhAX335 "Cronotune Platinum" EN
