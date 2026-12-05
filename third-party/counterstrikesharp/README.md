# CounterStrikeSharp 1.0.381-fakedemo.1

Пакет основан на официальном `counterstrikesharp-with-runtime-windows-1.0.381.zip`. Изменён файл `addons/counterstrikesharp/bin/win64/counterstrikesharp.dll`. Патч устраняет повторное освобождение двух обработчиков при завершении CS2. [Исходный коммит](https://github.com/roflmuffin/CounterStrikeSharp/tree/832d3893ee67de8d7c0fcc1ce837779ccf77b626) · [Обсуждение](https://github.com/roflmuffin/CounterStrikeSharp/pull/1482)

Для пересборки возьми коммит `832d3893ee67de8d7c0fcc1ce837779ccf77b626` с его подмодулями. Примени [правку выхода](css-callback-shutdown.patch) в корне CounterStrikeSharp. При сборке Windows SDK 10.0.19041.0 примени [правку совместимости](css-sdk-msvc2019.patch) в `libraries/hl2sdk-cs2` на коммите `58bebeb6e4aa342159638a88f6e4c05bd493e246`.

```powershell
$env:SEMVER = '1.0.381'
$env:GITHUB_SHA_SHORT = '832d389'
cmake -S . -B build-local -G 'Visual Studio 16 2019' -A x64
cmake --build build-local --target counterstrikesharp --config Release
```

Результат `build-local/Release/counterstrikesharp.dll` заменяет одноимённый файл в исходном ZIP. SHA-256 опубликованного артефакта при выпуске должен совпадать с `deps.json`.
