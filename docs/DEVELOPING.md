# Developer Guide / 开发者说明

## Build from source / 编译

Install the .NET 6 SDK. Install MelonLoader in your own copy of the game and run the game once to generate the interop assemblies. For compilation, place ModSettings 2.2.5 or 2.2.6 in the game's `Mods` folder. Run this PowerShell command from the repository root, replacing the example path with the directory containing `tld.exe`.

先安装 .NET 6 SDK、MelonLoader 和 ModSettings，并启动一次游戏生成编译所需的程序集。然后在仓库根目录运行下面的命令，把示例路径换成自己电脑上 `tld.exe` 所在的文件夹。

```powershell
dotnet build ./src/TTAirship.csproj -c Release "-p:GameRoot=C:/Games/TheLongDark"
```

Building `src/TTAirship.csproj` automatically builds `plugin/TTAirshipAudio.csproj` and embeds `TTAirshipAudio.dll` inside `TTAirship.dll` as a fallback. To build the audio plugin standalone:

编译 `src/TTAirship.csproj` 会自动编译 `plugin/TTAirshipAudio.csproj`，并将 `TTAirshipAudio.dll` 内嵌到 `TTAirship.dll` 中以便运行期自动补齐。如需单独编译音效插件：

```powershell
dotnet build ./plugin/TTAirshipAudio.csproj -c Release "-p:GameRoot=C:/Games/TheLongDark"
```

Copy `src/bin/Release/net6.0/TTAirship.dll` to the game's `Mods` folder and `plugin/bin/Release/net6.0/TTAirshipAudio.dll` to the game's `Plugins` folder. The geometry, textures, instrument labels, navigation data and audio are embedded when you build.

## Sound effects / 更换音效

A default build uses the included recordings. To change the exterior door opening sound, replace `src/Audio/outer_door_open.wav` with a mono or stereo 16-bit PCM WAV of the same name, then rebuild.

默认编译会保留发布版的声音。如果只想换开舱门的声音，把自己的 16 位 PCM WAV 命名为 `outer_door_open.wav`，替换 `src/Audio` 下的同名文件，然后重新编译。
