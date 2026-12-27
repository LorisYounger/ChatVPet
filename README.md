# ChatVPet

[English](README_en.md)

## 桌宠的生命只有两分钟，我要给她完整的一生

**ChatVPet** 是我们为《虚拟桌宠模拟器》开发的桌宠语言模型及配套聊天框架。早期桌宠 AI 聊天测试中，未经专门训练的模型常常反应慢、脱离设定或乱说话，因此我们开始收集玩家授权的聊天数据，训练专属的中文对话模型，并同步开发配套的聊天处理库与桌宠插件。

最新版模型 **ChatVPet-qw4-96e-v2**（及上一代轻量版 **ChatVPet-qw35-9B-v1**）均发布至 Hugging Face，提供完整 BF16 权重与面向本地部署的 GGUF 量化版。配套的 `ChatVPet.ChatProcess` 处理库和 `VPet.Plugin.ChatVPet` 插件支持对白与游戏操作分离、知识与记忆检索、日记及累计前情提要、宿主回执核对与崩溃恢复。

## 模型下载

### ChatVPet-qw4-96e-v2（推荐，当前最新）

基于重新整理优化的训练集（补全历史上下文、按 `ChatVPet.ChatProcess` 真实逻辑构造长对话并补强活动切换、截屏与点击互动）与剪枝后的 `Qwen/Qwen4-35B-A3B` 底座（40 层、每层 96 专家、每次激活 8 个）训练。以简体中文为主，同时也支持繁体中文和英文对话（英文偶尔可能带出几个中文字）。

| 仓库 | 格式与用途 | 推荐起步 |
|---|---|---|
| [LorisYounger/ChatVPet-qw4-96e-v2](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2) | 合并后的 BF16 权重（约 67 GB，33 个 Safetensors 分片），适用于 Transformers 加载或继续二次开发 | 完整目录下载 |
| [LorisYounger/ChatVPet-qw4-96e-v2-GGUF](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2-GGUF) | 面向 llama.cpp / LM Studio 的量化版（Q6_K、Q5_K_M、Q4_K_M）及可选 F16 视觉投影（mmproj） | 16 GB+ 显存选 **Q6_K**；12 GB 显存选 **Q5_K_M** |

运行 v2 GGUF 需要支持 `qwen4exp` 架构的 llama.cpp 或 LM Studio。启动时将词嵌入大表放内存（`-ot 'per_layer_token_embd=CPU'`）、其余全放 GPU，12 GB 显存即可运行 `Q5_K_M`（实测 11.04 GiB 显存、148 tok/s）：

```sh
llama-server -m ChatVPet-qw4-96e-v2-Q5_K_M.gguf \
  --alias chatvpet --host 127.0.0.1 --port 8080 \
  -ngl 99 -ot 'per_layer_token_embd=CPU' -np 1 -c 8192 \
  --jinja --reasoning off --repeat-penalty 1.08
```

如需省去外部视觉模型直接发图，可额外下载 `mmproj-ChatVPet-qw4-96e-v2-F16.gguf`（858 MiB）并在命令末尾追加 `--mmproj mmproj-ChatVPet-qw4-96e-v2-F16.gguf`（12 GB 显存可加 `--no-mmproj-offload`）。

### ChatVPet-qw35-9B-v1（轻量 9B 备选）

如果机器显存低于 10 GB 或内存不足 24 GB，仍可使用上一代基于 `Qwen/Qwen3.5-9B` 的 9B 稠密版：

| 仓库 | 格式与用途 | 推荐起步 |
|---|---|---|
| [LorisYounger/ChatVPet-qw35-9B-v1](https://huggingface.co/LorisYounger/ChatVPet-qw35-9B-v1) | 合并后的 BF16 权重（约 19.3 GB，4 个 Safetensors 分片） | 完整目录下载 |
| [LorisYounger/ChatVPet-qw35-9B-v1-GGUF](https://huggingface.co/LorisYounger/ChatVPet-qw35-9B-v1-GGUF) | 面向 llama.cpp / LM Studio 的量化版（Q5_K_M、Q6_K、Q4_K_M）与可选 F16 视觉投影 | **Q5_K_M**（6.19 GiB，纯文字版） |

在插件设置页接入时，勾选“使用 ChatVPet 专用提示词”，插件会自动使用与模型包内 `system_prompt.txt` 一致的专用模板（[system-chatvpet-template.txt](training/chatvpet/system-chatvpet-template.txt)）。详细评测指标、量化档对比、SHA-256 校验与看图参数见 [Release.md](Release.md) 及模型卡：[v2 BF16](docs/models/ChatVPet-qw4-96e-v2/README.md) · [v2 GGUF](docs/models/ChatVPet-qw4-96e-v2-GGUF/README.md) · [v1 BF16](docs/models/ChatVPet-qw35-9B-v1/README.md) · [v1 GGUF](docs/models/ChatVPet-qw35-9B-v1-GGUF/README.md)。

## 对白与操作分工

为了让桌宠聊得自然，同时保证查价、购买、喂食和活动等游戏操作可靠，聊天与操作采用分工架构：

- **ChatVPet** 负责角色对白、说话表情和意图抬头。普通聊天直接回复；需要查信息、操作桌宠、翻旧账、看屏幕、播动画或退出游戏时，在首行附上 `[delegate]`、`[recall]`、`[screenshot]`、`[animation]`、`[quit]` 等标签。
- **ChatVPetProcess** 负责按存档管理会话、检索相关知识与记忆、整理日记和累计前情提要、拼装协议消息，并追踪操作回执。
- **ToolCallAI**（另配支持工具调用与视觉的通用模型，例如 DeepSeek 或 OpenAI 模型）负责根据玩家原话、桌宠初答和现场状态选择工具、识别截图以及生成日记摘要。
- **桌宠插件** 负责在执行前核对预算、单价、库存和当前状态，执行后向宿主保存回执，再由 **ChatVPet** 把实际结果告诉玩家。重新生成回答不会重复消费。

在模拟商店与桌宠联调中，Q5_K_M 负责对白并搭配独立操作模型通过了 21/21 项联调；由 Q5_K_M 兼任操作模型仅通过 9/21 项，因此部署时建议保持对白与操作分离。

## 仓库内容

| 项目 / 文档 | 说明 |
|---|---|
| [ChatVPet.ChatProcess](ChatVPet.ChatProcess) | .NET 8 聊天处理库，负责知识与历史检索、日记和累计提要、协议解析、模型调用与回执管理 |
| [VPet.Plugin.ChatVPet](VPet.Plugin.ChatVPet) | .NET 8 Windows/WPF 桌宠插件，接入《虚拟桌宠模拟器》，提供状态读取、物品和活动工具、气泡与语音 |
| [ChatVPetProcess.md](ChatVPetProcess.md) | 处理库的安装方式、接口配置、对话协议与回执规范 |
| [VPet.Plugin.ChatVPet/README.md](VPet.Plugin.ChatVPet/README.md) | 插件存档格式、API 配置、编译及离线验证说明 |
| [Release.md](Release.md) | 模型各版本发布记录与评测摘要 |

开发时直接打开 [ChatVPet.sln](ChatVPet.sln) 即可。

## 项目进度

- **数据征集**：通过 [ChatGPT for 创意工坊作者](https://steamcommunity.com/sharedfiles/filedetails/?id=3157090829) 在玩家同意后持续收集简体中文对话数据。
- **初代验证（2024-05-15）**：基于 ChatGLM-6B 训练 `ChatVPet_v0.11`，验证早期流程。
- **框架重写（2026-11）**：完成 `ChatVPetProcess` 与桌宠插件重写，实现分离式协议、记忆检索、日记与累计前情提要、宿主回执与重启恢复。
- **v1 模型发布（2026-11-24）**：发布基于 Qwen3.5-9B 的 `ChatVPet-qw35-9B-v1`（BF16 与 GGUF 量化版）。
- **v2 模型发布（2026-12-27，当前阶段）**：基于重新整理优化的训练集与剪枝 Qwen4-35B-A3B（96 专家 / Top-8）发布 `ChatVPet-qw4-96e-v2`（BF16、GGUF 量化版及可选 F16 视觉投影），大幅改善长对话压缩提要、日记检索与活动启停切换。
- **后续方向**：继续收集真实对话与玩家反馈，持续打磨日常陪伴感与多语言表现。

## 训练数据与许可

- **训练数据**：均在玩家同意后收集，不提供公开下载，详见 [训练协议](TrainingProtocol.md)。
- **代码许可**：本仓库源码采用 [GPL-3.0](LICENSE)。
- **模型许可**：`ChatVPet-qw4-96e-v2`、`ChatVPet-qw35-9B-v1` 及对应 GGUF 量化权重随模型仓库采用 Apache 2.0。
