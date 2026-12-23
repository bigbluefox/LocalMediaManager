# 设计说明

## 程序形态

本方案采用 Windows WPF 桌面程序，所有数据保存在本地 SQLite 文件中。程序不依赖网络服务，也不需要额外的数据库服务器。

选择桌面程序的原因：

- 需求涉及本地目录遍历、改名、迁移和归档，桌面程序权限模型更直接。
- WPS/Office COM 等本地能力更适合在桌面进程中调用。
- SQLite 单文件便于备份和迁移。

## 分层结构

- `MediaManager.Core`：与界面和存储无关的领域模型、配置模型、服务接口。
- `MediaManager.Infrastructure`：EF Core SQLite 上下文、文件扫描、文件操作、审计日志。
- `MediaManager.Metadata`：可插拔的元数据 Provider。
- `MediaManager.App`：WPF 界面和应用启动配置。

主流程不直接依赖具体元数据实现，而是通过 `FileTypeRule.Provider` 分发到对应 Provider。新增格式时优先修改配置；只有需要新解析能力时才新增 Provider。

## 数据库表

| 表 | 用途 |
|---|---|
| `Files` | 文件索引与元数据 |
| `ScanRoots` | 扫描根目录 |
| `ArchiveFolders` | 归档目录 |
| `FileOperations` | 改名/迁移/归档审计日志 |

`Files.Path` 建立唯一索引，`Category`、`ModifiedAt`、`Hash` 建立普通索引，`(Category, ModifiedAt)` 建立复合索引供“按大类筛选 + 修改时间排序”的分页列表直接按索引顺序读取。

### 检索与全文索引

`Files_fts` 是 SQLite FTS5 虚拟表（trigram 分词），覆盖 `FileName / Path / Title / Author` 四列，rowid 与 `Files.rowid` 一一对应：

- `Files` 上的插入/删除/更新触发器自动同步索引；更新触发器只在上述四列出现在 `SET` 子句时触发，因此仅刷新 `LastScannedAt` 不会重建索引。
- 启动时若 `Files` 与 `Files_fts` 行数不一致（例如升级到本版本之前的旧库），自动补齐缺失的索引行。
- 搜索词 ≥3 个字符时使用 `Files_fts MATCH`（短语匹配，与原 `LIKE '%x%'` 子串语义一致）；不足 3 个字符时 trigram 无法命中，自动回退到 `LIKE`。
- 运行时 SQLite 若不支持 FTS5，全文索引被禁用，搜索全部回退到 `LIKE`，功能不受影响。
- 限制：请勿对本库执行 `VACUUM`，它可能重排无 INTEGER PRIMARY KEY 表的 rowid，导致全文索引与 `Files` 行错位。

检索入口统一为 `MediaManager.Infrastructure.Data.FileQuery.Apply`，列表查询不读取 `MetadataJson/Hash` 等大字段且不做变更跟踪。

## 扫描流程

1. 从 `ScanRoots` 读取启用的根目录。
2. 使用显式栈递归目录，跳过配置中的排除目录。目录树只遍历一次，先收集路径再处理，用其数量作为进度总数。
3. 对每个文件读取基本信息：扩展名、大小、时间。
4. 按配置决定是否计算 SHA256。
5. 与数据库中已有路径比较，新增或更新记录。
6. 未在本次扫描中出现的记录标记为 `Missing`。
7. 深度元数据扫描单独执行，避免拖慢快速扫描。

## 文件操作安全策略

- 改名、迁移、归档都先检查目标路径是否存在。
- 目标文件重名时自动追加 `_1`、`_2` 等后缀，不覆盖已有文件。
- 每次操作写入 `FileOperations` 日志，记录旧路径、新路径和结果。
- 首版不实现删除，降低误操作风险。

## 元数据 Provider

| Provider | 适用类型 | 依赖 |
|---|---|---|
| `Ffprobe` | 视频、音频 | ffprobe 可执行文件 |
| `Image` | 图片 | 自研文件头解析，支持 JPEG/PNG/GIF/BMP |
| `Pdf` | PDF | PdfPig |
| `OpenXml` | docx/xlsx/pptx | DocumentFormat.OpenXml |
| `None` | 其它格式 | 无 |

WPS 私有格式目前配置为 `None`。若本机安装 WPS/Office，可后续扩展一个 COM Provider，并通过配置启用。
