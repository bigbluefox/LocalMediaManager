# 配置说明

配置文件为 `MediaManager.App/appsettings.json`，构建后会复制到输出目录。

## 全局参数

| 参数 | 说明 |
|---|---|
| `DatabasePath` | SQLite 数据库路径，相对路径基于应用输出目录 |
| `ArchiveRoot` | 默认归档目录 |
| `LogDirectory` | 日志文件目录，每天一个 `app-yyyyMMdd.log` |
| `PageSize` | 文件列表默认每页条数，界面可切换 50/100/200/500 |
| `FfprobePath` | ffprobe 完整路径；为空时使用 PATH 中的 `ffprobe` |
| `CalculateHash` | 快速扫描时是否计算 SHA256 |
| `SkipUnlistedFiles` | 为 `true` 时只扫描 `FileTypes` 中配置了规则的扩展名 |
| `HashMaxBytes` | 超过该大小的文件不计算哈希，单位为字节 |
| `ExcludedDirectories` | 扫描时跳过的目录名 |

## 文件类型规则

`FileTypes` 是数组，每项字段如下：

| 字段 | 说明 |
|---|---|
| `Name` | 规则名称，仅用于展示 |
| `Extensions` | 扩展名数组，不区分大小写 |
| `Category` | 分类：`Video`、`Audio`、`Image`、`Document`、`Archive`、`EBook`、`Other` |
| `Provider` | 元数据 Provider：`Ffprobe`、`Image`、`Pdf`、`OpenXml`、`None` |
| `Enabled` | 是否启用该规则 |

### 示例

新增一种电子书格式：

```json
{
  "Name": "电子书-新增",
  "Extensions": [ ".txt" ],
  "Category": "EBook",
  "Provider": "None",
  "Enabled": true
}
```

## ffprobe 配置

程序按以下顺序自动查找 ffprobe：

1. `FfprobePath` 配置的路径（相对路径基于应用输出目录）
2. 系统 `PATH` 中的 `ffprobe` / `ffprobe.exe`
3. `%ProgramFiles%\ffmpeg\bin`
4. 应用启动目录

如果自动查找不到，可填写完整路径：

```json
"FfprobePath": "C:\\Tools\\ffmpeg\\bin\\ffprobe.exe"
```

未找到 ffprobe 时：

- 会自动通过 Windows 资源管理器的属性系统读取音视频基础元数据（时长、分辨率、编码、码率等）；
- 日志会记录警告，并提示配置 `FfprobePath` 以获得更完整的信息；
- 之前因缺少 ffprobe 而标记为 `MetaError` 的记录会恢复为 `Normal`，不会一直显示错误；
- 配置好 ffprobe 后再次执行“深度元数据”即可补齐帧率、采样率、声道数等详细字段。

## WPS 与旧版 Office

`.wps`、`.et`、`.dps`、`.doc`、`.xls`、`.ppt` 当前使用 `None` Provider，只记录基本文件信息。

如需提取这些格式的元数据，可在后续版本中：

1. 实现基于本机 WPS/Office COM 的 Provider；
2. 在 `FileTypes` 中将对应规则的 `Provider` 改为新 Provider 名称；
3. 在 `MetadataExtractor` 中注册该 Provider。

这样做不会影响主流程和已有数据。
