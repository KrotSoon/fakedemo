# Сторонние компоненты

FakeDemo скачивает и устанавливает в CS2 следующие компоненты.

| Компонент | Версия | Лицензия | Откуда |
|---|---|---|---|
| Metamod:Source | 2.0.0-git1493 | zlib/libpng | https://www.metamodsource.net |
| CounterStrikeSharp (+ .NET runtime) | 1.0.381-fakedemo.1 | GPL-3.0 | [Исходники, правки и сборка](third-party/counterstrikesharp/README.md) |
| CS2-Bot-Controller | 0.9.2 | AGPL-3.0 | https://github.com/XBribo/CS2-Bot-Controller |

FakeMimic использует API CS2-Bot-Controller; исходники FakeMimic, FakeMimicApi и FakeDirector лежат в `src/` этого репозитория.

Окно меню `overlay\FakeDemoOverlay.exe` содержит Microsoft WebView2 SDK 1.0.2903.40 (BSD-3-Clause, текст лицензии в `overlay\WebView2-LICENSE.txt`); сам WebView2 Runtime уже есть в Windows 10/11.
Точные условия смотри в лицензиях самих проектов.
