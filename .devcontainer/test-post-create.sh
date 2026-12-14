#!/usr/bin/env bash

set -euo pipefail
cd "$(dirname "$0")/.."

scratch=$(mktemp -d)
trap 'rm -f "$scratch"/bin/{dotnet,npm,pg_isready} "$scratch"/profile/.bashrc "$scratch"/{calls,output}; rmdir "$scratch"/{bin,profile} "$scratch"' EXIT
mkdir "$scratch/bin" "$scratch/profile"
export CRONOTUNE_TEST_CALLS="$scratch/calls"
export CRONOTUNE_TEST_CLIENT="$PWD/frontend/client"
touch "$CRONOTUNE_TEST_CALLS"

cat > "$scratch/bin/dotnet" <<'STUB'
#!/usr/bin/env bash
case "$1" in
    tool) exit 0 ;;
    restore) printf 'dotnet %s\n' "$*" >> "$CRONOTUNE_TEST_CALLS" ;;
    *) exit 1 ;;
esac
STUB
cat > "$scratch/bin/npm" <<'STUB'
#!/usr/bin/env bash
case "$1" in
    install) exit 0 ;;
    ci)
        test "$PWD" = "$CRONOTUNE_TEST_CLIENT" || exit 1
        printf 'npm ci (frontend/client)\n' >> "$CRONOTUNE_TEST_CALLS"
        ;;
    *) exit 1 ;;
esac
STUB
printf '#!/usr/bin/env bash\nexit 0\n' > "$scratch/bin/pg_isready"
chmod +x "$scratch"/bin/{dotnet,npm,pg_isready}

# Keep the bootstrap's shell profile and setup side effects in the test fixture.
HOME="$scratch/profile" PATH="$scratch/bin:$PATH" "$BASH" .devcontainer/post-create.sh > "$scratch/output"

expected=$'dotnet restore backend/Cronotune.slnx\nnpm ci (frontend/client)'
actual=$(< "$CRONOTUNE_TEST_CALLS")
if [[ "$actual" != "$expected" ]]; then
    printf 'Expected setup to restore both projects. Recorded calls:\n%s\n' "${actual:-(none)}" >&2
    exit 1
fi

grep -Fq 'dotnet run --project backend/src/Cronotune.Api' "$scratch/output"
grep -Fq 'cd frontend/client && npm start' "$scratch/output"
grep -Fq 'dotnet ef database update --project backend/src/Cronotune.Infrastructure --startup-project backend/src/Cronotune.Api' "$scratch/output"
printf 'post-create restores both projects and prints commands from the workspace root\n'
