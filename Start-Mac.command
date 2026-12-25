#!/bin/zsh
set -eu
cd "${0:A:h}"
if ! command -v dotnet >/dev/null; then
  for candidate in "$HOME/.dotnet" /usr/local/share/dotnet "$PWD/../work/sdk"; do
    if [[ -x "$candidate/dotnet" ]]; then
      export DOTNET_ROOT="$candidate"
      export PATH="$candidate:$PATH"
      break
    fi
  done
fi
if ! command -v dotnet >/dev/null; then
  echo 'Установите .NET 10 SDK с https://dotnet.microsoft.com/download/dotnet/10.0 и повторите запуск.'
  exit 1
fi
dotnet build Converter.Server -c Release
address=http://127.0.0.1:5184
echo "Конвертер откроется по адресу $address. Для остановки нажмите Ctrl+C."
(
  for attempt in {1..30}; do
    if curl -fs "$address/" >/dev/null; then
      open "$address/"
      exit 0
    fi
    sleep 1
  done
) &
exec dotnet run --project Converter.Server -c Release --no-build
