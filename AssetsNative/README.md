# 0x0E 模型解码器

Win32 DLL 使用 Crypto++ 8.9.0 的八种分组密码解码此客户端的 0x0E 模型。普通构建直接复制仓库内的 DLL。模型 0x0A、0x0C、贴图与骨骼渲染均由托管程序实现。

要重建 DLL，下载 [Crypto++ 8.9.0 源码](https://codeload.github.com/weidai11/cryptopp/zip/refs/tags/CRYPTOPP_8_9_0)，核对 ZIP 的 SHA-256 为 `B885403CB13D490BEBE90F25FAD7150B88857F7ACF3BD8B9CA1CEC04C9EC8A51`，解压后在 VS 2022 x86 Native Tools 命令提示符中运行 `powershell -File Rebuild.ps1 -CryptoSource <源码目录>`。库的许可保存在相邻的 CryptoPP-License.txt。
