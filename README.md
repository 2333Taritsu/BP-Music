# BP Music

Windows 桌面播放器，可随《英雄联盟》客户端状态自动切换本地音乐。支持阶段歌单、随机起播和四套界面主题。

## 使用

1. 在 GitHub Releases 下载 `BPMusic.exe`，并安装 Windows x64 版 .NET 10 Desktop Runtime。[下载运行时](https://dotnet.microsoft.com/download/dotnet/10.0)
2. 打开播放器，点击「演示模式」即可用程序合成的音轨体验切歌。通过「添加音乐」或拖放导入本地 MP3、WAV、FLAC、M4A、AAC、WMA。能否播放某个文件取决于 Windows 解码器。
3. 打开英雄联盟并勾选「跟随游戏」。大厅与排队共用歌单。切换到另一份歌单时，播放器随机选一首起播。禁用歌单为空时沿用选人歌单。进局停播，结算时播放结算歌单。
4. 用「新建」创建不同风格的播放集。每个播放集独立保存各阶段歌单，切换播放集后会按当前游戏阶段使用对应歌单。可重命名或删除播放集，至少保留一个。

## 客户端联动与本地数据

程序对本机 League Client API 发起两种只读请求。游戏阶段来自 `GET /lol-gameflow/v1/gameflow-phase`。选人时通过 `GET /lol-champ-select/v1/session` 区分禁用和选人。连接凭据在运行时从客户端的 lockfile、启动参数或当前 WeGame 客户端的本机启动日志读取，仅用于向 `127.0.0.1` 发请求。播放器使用 Riot 公开的根证书校验连接。

播放集和歌单保存在 `%USERPROFILE%\.bp-music\playlists.json`。添加或移除曲目、切换或管理播放集时立即保存，每次启动自动载入上次使用的播放集。主文件损坏时会尝试从同目录的 `playlists.backup.json` 恢复。旧版单套歌单会迁移为「默认播放集」；首次升级也会按阶段合并 Windows 应用重定向目录中可读取的 BP Music 歌单，保留顺序并去重。音频仍从原路径播放，移动硬盘暂时断开时歌单记录会保留。分享问题反馈时请省略歌单路径、客户端日志和 lockfile。

League Client API 对第三方应用无官方支持。早期版本曾在一台 Windows 机器上验证国服 WeGame 大厅自动播放。不同客户端版本及其他区服的联动情况有待验证。[League Client API 文档](https://developer.riotgames.com/docs/lol#league-client-api)

## 构建

在 Windows 上使用 .NET 10 SDK。

```powershell
dotnet publish BPMusic.csproj -c Release -r win-x64 --self-contained false -o release
```

## 许可与声明

项目代码、原创界面素材和程序合成的演示音乐采用 MIT 许可证。Riot 的公开根证书来自其开发者网站，单独列于第三方说明。[项目许可证](LICENSE) · [第三方说明](THIRD-PARTY-NOTICES.md)

请导入你有权使用的本地音频。歌曲及录音的权利归其各自权利人。

BP Music isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are trademarks or registered trademarks of Riot Games, Inc.
