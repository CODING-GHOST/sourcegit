#!/usr/bin/env bash

set -euo pipefail

cd build

mkdir -p SourceGit.app/Contents/Resources
mv SourceGit SourceGit.app/Contents/MacOS
cp resources/app/App.icns SourceGit.app/Contents/Resources/App.icns
sed "s/SOURCE_GIT_VERSION/$VERSION/g" resources/app/App.plist > SourceGit.app/Contents/Info.plist
rm -rf SourceGit.app/Contents/MacOS/{*.dSYM,*.pdb}

case "$RUNTIME" in
  osx-arm64) ARCH=arm64 ;;
  osx-x64)   ARCH=x86_64 ;;
  *) echo "Unsupported RUNTIME: $RUNTIME" >&2; exit 1 ;;
esac

# 在签名前验证主程序和更新助手架构，防止交叉编译产物混用。
for executable in SourceGit SourceGit.Updater; do
  file="SourceGit.app/Contents/MacOS/$executable"
  if [[ "$executable" == SourceGit || -f "$file" ]]; then
    lipo -verify_arch "$ARCH" "$file"
  fi
done

clang -arch "$ARCH" ../tools/setsid-macos/setsid.c -o SourceGit.app/Contents/MacOS/setsid -mmacosx-version-min=13.0
codesign --force --deep --sign - SourceGit.app
codesign --verify --deep --strict --verbose=2 SourceGit.app

zip "sourcegit_$VERSION.$RUNTIME.zip" -r SourceGit.app
