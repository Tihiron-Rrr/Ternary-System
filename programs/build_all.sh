#!/bin/bash
# Build all .tas files in subdirectories
ASM_DIR="/home/TihironRrr/.openclaw/workspace/ternary/assembler/Assembler"
PROG_DIR="/home/TihironRrr/.openclaw/workspace/ternary/programs"
cd "$ASM_DIR"
for f in "$PROG_DIR"/level*/*.tas; do
    dir=$(dirname "$f")
    base=$(basename "$f" .tas)
    out="$dir/$base.ter"
    echo "Assembling: $f -> $out"
    dotnet run --project . "$f" -o "$out" 2>&1 | tail -1
done
echo "Done."
