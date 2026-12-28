#!/bin/bash
# Publica la versión del proyecto con sus paquetes y sus novedades de CHANGELOG.md. Cada número se publica una sola
# vez: si ya existe, no hace nada.
# Uso: publish-version.sh <carpeta con los artefactos de los paquetes>
set -euo pipefail

packages="$1"
scripts="$(dirname "$0")"
version="$("$scripts/version.py")"
tag="v$version"

if gh release view "$tag" > /dev/null 2>&1; then
  echo "OBD CarScan $version ya está publicada"
  git fetch --quiet --depth 1 origin "refs/tags/$tag:refs/tags/$tag"
  if ! git diff --quiet "$tag" HEAD -- service/src frontend/src data; then
    echo "::warning::La aplicación ha cambiado desde la $version. Para publicarla, sube <Version> y cuenta sus novedades en CHANGELOG.md"
  fi
  exit 0
fi

cat "$packages"/*/SHA256SUMS > SHA256SUMS
gh release create "$tag" "$packages"/*/*.tar.gz "$packages"/*/*.zip SHA256SUMS \
  --target "$GITHUB_SHA" \
  --title "OBD CarScan $version" \
  --latest \
  --notes "$("$scripts/version.py" notes)

---

**Todavía no se ha probado con un cable real ni en ningún coche.** Toma las lecturas como sin validar. Solo lee: no puede cambiar nada en el coche.

En Ubuntu, descarga el \`.tar.gz\`, descomprímelo y ejecuta \`./instalar.sh\`. En el [manual](https://github.com/$GITHUB_REPOSITORY/blob/main/docs/MANUAL.md) está el resto."
