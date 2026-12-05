# 应用预览图上传

投稿向导的「补充信息」页支持上传应用预览图，接口与网页端共用 `/api/oss-sign`。

- 用途固定为 `purpose: "preview"`。
- 客户端先经 `PreviewImageProbe` 检查扩展名、文件头、单张 5 MB、最长边 8192 px、总像素 4000 万。
- 单次投稿最多 5 张；上传成功的地址写入 `SubmitDraft.Previews`，提交时作为 `previews[]` 发送。
- 回填地址必须是 `https://api.classsoftwarehub.cn/api/preview?k=…`，不要保存 OSS 公网直链。
- 上传后 15 分钟内未完成投稿，服务端会按孤儿对象清理。
- 服务端读取时还会再次校验尺寸/像素并拒绝伪造图片；桌面端本地预检不能替代服务端校验。
