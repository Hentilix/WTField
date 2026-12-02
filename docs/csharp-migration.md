# WTField C# 迁移清单

使用 Godot 4.6.1 .NET x64、4.6.1 .NET 导出模板及 `Godot.NET.Sdk/4.6.1`。桌面目标为 `net8.0`，验证机使用 x64 .NET SDK 10.0.401。修改 C# 后需重新构建程序集。Windows x86_64 Release 产物位于 `dist/WTField-CSharp-Windows-x86_64/`，启动时需保留可执行文件、PCK 和同目录的数据文件夹。

## 脚本映射

| 原 GDScript | C# |
|---|---|
| `scene/audio_manager.gd` | `scene/AudioManager.cs` |
| `scene/audio_settings.gd` | `scene/AudioSettings.cs` |
| `scene/bullet.gd` | `scene/Bullet.cs` |
| `scene/buff_controller.gd` | `scene/BuffController.cs` |
| `scene/player.gd` | `scene/Player.cs` |
| `scene/pickup.gd` | `scene/Pickup.cs` |
| `scene/game.gd` | `scene/Game.cs` |
| `scene/enemy.gd` | `scene/Enemy.cs` |
| `scene/enemy_director.gd` | `scene/EnemyDirector.cs` |
| `scene/explosion.gd` | `scene/Explosion.cs` |
| `resources/config/pickup_config.gd` | `resources/config/PickupConfig.cs` |
| `resources/config/enemy_config.gd` | `resources/config/EnemyConfig.cs` |
| `tests/test_buff_system.gd` | `tests/BuffTests.cs` |
| `tests/test_enemy_system.gd` | `tests/EnemyTests.cs` |
| `tests/test_audio_system.gd` | `tests/AudioTests.cs` |

未迁移的仓库脚本为 0 个。`.godot/` 中原有的 `updates_visual.gd`、`verify_spawn_timing.gd`、`verify_survival_runtime.gd`、`visual_smoke.gd` 属本地缓存区辅助脚本，可能仍使用旧脚本路径和方法名。

AudioManager 仍通过场景自加载，场景根节点使用 C#。原有音量配置路径、键名和格式可继续使用。场景和资源由 Godot 重挂并保存，额外恢复了原有资源 UID 及未替换依赖的 UID。对照检查了八个场景和七份配置的序列化值。

## 构建与回归

```powershell
dotnet build WTField.sln
godot --headless --path . res://tests/BuffTests.tscn
godot --headless --path . res://tests/EnemyTests.tscn
godot --headless --path . res://tests/AudioTests.tscn
```

`godot` 指向 .NET 编辑器。Debug 和 Release 构建均为零警告、零错误。八个场景逐一实例化并运行了物理帧。自动测试与原版的断言数量及已知失败一致。

| 测试 | 结果 |
|---|---|
| Buff | 118 项，0 失败 |
| 敌人 | 270 项，2 失败，退出码 1 |
| 音频 | 76 项，0 失败 |

敌人套件的两个已知失败位于外墙格心 `(0, 8)`、`(15, 8)`。玩家、敌人和子弹无法穿墙的断言通过。音频套件刻意写入损坏配置，Godot 输出预期的解析诊断。部分无头运行退出时仍报告 ObjectDB 泄漏或资源占用，原版亦有同类退出诊断。

## Windows Release 与回滚

使用现有 Windows Desktop 预设完整导出。导出包通过 D3D12 启动，图形界面中观察到移动、射击、Esc 打开和关闭设置、敌人伤害及回合结束。使用同一迁移版本的项目在 WASAPI 驱动上测得音乐与射击音效的总线电平。重开由敌人和音频套件覆盖。对导出窗口的自动点击未确认成功重开。

迁移提交依次为 `79e3e55`、`541d2d1`、`96129c8`、`bb6e49c`、`3f09c2d`、`e9be889`。整批回退时按逆序 revert，原版起点为 `4a9541d`。
