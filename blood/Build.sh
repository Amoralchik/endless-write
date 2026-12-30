#!/bin/sh
# Builds EndlessWriteBlood.exe next to this file. Run it in Git Bash. Another name can be given: Build.sh Other.exe
# Needs Blood 0.0.23 on the PATH, Clang 20 or later in BLOOD_CC, and the Windows SDK. Changes nothing on the computer.
cd "$(dirname "$0")" || exit 1
# The icon of the exe. Blood has no setting for it, but the linker also reads its input from LINK.
res="$(cygpath -m "$(mktemp -d)")/endless.res"
"$(dirname "$BLOOD_CC")/llvm-rc" -FO "$res" app/native/endless.rc || exit 1
# vcruntime is put into the exe, because not every computer has VCRUNTIME140.dll. The rest of the C library is part of Windows 10.
blood check app && LINK="$res libvcruntime.lib" blood build endless.main -o "${1:-EndlessWriteBlood.exe}"
