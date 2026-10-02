#!/bin/sh
# build.sh -- the core on Linux / macOS (the counterpart of build.ps1):
# build/libugcc_core.so (.dylib on macOS) and build/core_test.
#   sh core/build.sh [debug]
# libopus (core/third_party/opus, a submodule at v1.4) is compiled into
# build/libopus.a once (delete it to rebuild).  CC picks the compiler (cc).
set -e
here=$(cd "$(dirname "$0")" && pwd)
root=$(dirname "$here")
out="$root/build"
cc=${CC:-cc}
mkdir -p "$out"
if [ "$1" = "debug" ]; then opt="-O0 -g"; else opt="-O2"; fi
case "$(uname -s)" in
	Darwin) lib="libugcc_core.dylib"; shared="-dynamiclib -install_name @rpath/libugcc_core.dylib" ;;
	*) lib="libugcc_core.so"; shared="-shared" ;;
esac

# ---- libopus --------------------------------------------------------------------
opus="$here/third_party/opus"
[ -f "$opus/include/opus.h" ] || { echo "libopus is missing: git submodule update --init (core/third_party/opus)"; exit 1; }
if [ ! -f "$out/libopus.a" ]; then
	objdir="$out/opus_obj_posix"
	rm -rf "$objdir"; mkdir -p "$objdir"
	for dir in celt silk silk/float src; do
		for f in "$opus/$dir"/*.c; do
			case "$f" in *_demo.c|*_compare.c) continue ;; esac
			o="$objdir/$(echo "$dir" | tr / _)_$(basename "$f" .c).o"
			$cc -c $opt -fPIC -w -DOPUS_BUILD -DVAR_ARRAYS -DHAVE_LRINTF -DOPUS_HAVE_LRINTF \
				-I"$opus/include" -I"$opus/celt" -I"$opus/silk" -I"$opus/silk/float" -I"$opus" "$f" -o "$o"
		done
	done
	ar rcs "$out/libopus.a" "$objdir"/*.o
	echo "built $out/libopus.a"
fi

# ---- the core -------------------------------------------------------------------
src="$here/src"
files=""
mods=""
for f in chart judge score render_project config input_sides gz ufile src_chart gamedir texdec media stage items rules datfile json project stagebuild; do
	mods="$mods $src/$f.c"
done
files="$mods $src/ugcc_api.c"
warn="-Wall -Wextra -Wno-unused-parameter -Wno-missing-field-initializers -Wno-sign-compare"
defs="-D_POSIX_C_SOURCE=200809L -D_DEFAULT_SOURCE"
$cc -std=c11 $opt -fPIC $warn $defs -I"$src" -I"$opus/include" $shared \
	-o "$out/$lib" $files "$out/libopus.a" -lm
$cc -std=c11 $opt $warn "$here/tests/core_test.c" -L"$out" -lugcc_core -Wl,-rpath,'$ORIGIN' -o "$out/core_test"
# the stage build (docs/stage-project.md): the modules as sources
$cc -std=c11 $opt $warn $defs -I"$src" -I"$opus/include" "$here/tools/ugcc_build.c" $mods "$out/libopus.a" -lm -o "$out/ugcc_build"
echo "built $out/$lib, $out/core_test, $out/ugcc_build"
