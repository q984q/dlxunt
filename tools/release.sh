#!/bin/sh
# Новая версия: tools/release.sh 1.2.3 "Что изменилось"
set -e
cd "$(dirname "$0")/../docs"
sed -i "s/^const VERSION = .*/const VERSION = '$1';/; s/^const CHANGES = \[/const CHANGES = [\n  ['$1', '$2'],/" version.js
echo "{\"version\":\"$1\"}" > version.json
sed -i "s/?v=[0-9.]*\"/?v=$1\"/g" index.html
