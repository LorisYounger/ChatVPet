---
language:
- zh
- en
license: apache-2.0
library_name: transformers
pipeline_tag: image-text-to-text
base_model: Qwen/Qwen4-35B-A3B
base_model_relation: finetune
tags:
- conversational
- vpet
- qwen4
---

# ChatVPet-qw4-96e-v2

[English](README_en.md)

这是《虚拟桌宠模拟器》里萝莉斯的 v2 对话模型。

本仓库放的是合并后的 BF16 原权重（33 个 Safetensors 分片，约 67 GB），主要给二次微调、评测或自己做量化用。如果只是在本地电脑跑桌宠聊天，直接去 [GGUF 量化仓库](https://huggingface.co/LorisYounger/ChatVPet-qw4-96e-v2-GGUF) 下载 `Q5_K_M` 或 `Q6_K` 就够了。

## v2 相比 v1 改了什么

v2 主要有两块大改动：整套训练集重新整理优化过一遍，底座也换成了剪枝后的 Qwen4 MoE。

- **重新整理并优化了训练集**：
  - 把积累的玩家授权真实对话和历史素材全量重新审校了一遍，补回了之前丢失或被截断的完整上下文（多轮历史、引用、日记、前情提要和宿主回执），并清理掉容易带偏口吻的脏样本。
  - 直接按 `ChatVPet.ChatProcess` 的真实运行逻辑构造长对话样本，覆盖连续聊天、历史压缩后的累计提要、记忆检索、临时改口、游戏事件和工具回执。
  - 针对日常使用里容易出戏的场景做了专门补强，包括工作/学习/玩耍等活动的开启、停止与切换，画面变化后重新截屏，点击互动时不再照读台词参考，以及中途手动停掉活动时不误报“已完成”；同时保留了日常陪伴的自然口吻。
  - 全部训练样本入训前都通过真实的 C# `ChatProtocol.TryParse` 协议校验，保证首行标签、表情和纯对白正文一致。
- **剪枝后的 Qwen4 MoE 底座**：从 `Qwen/Qwen4-35B-A3B` 裁掉低频专家，保留 40 层、每层 96 个路由专家，每次推理只激活 8 个。文本主干约 14.9B，每次实际计算量跟 3B 模型差不多，生成速度比上一代 9B 稠密模型快不少。模型另带一张约 20.5B 参数的每层词嵌入表（`per_layer_token_embd`），转 GGUF 后可以留在内存里，不吃显存。
- **多语言支持**：以简体中文为主，现已支持繁体中文与英文对话；不过英文支持还不够彻底，长对话里偶尔会带出几个中文字。

## 评测数据

固定开发集（1,462 条旧验证对话，含 484 条多轮对话，共 36,710 个桌宠回复 token）上的验证 loss：

- 全部回复 token 平均 loss：`1.66717`（PPL `5.29715`）
- 按对话平均 loss：`1.48580`（其中 484 条多轮对话为 `1.69751`）

三套独立回归测试（`temperature=0`、`max_new_tokens=160`，全部过一遍真实的 C# `ChatVPet.ChatProcess.ChatProtocol.TryParse` 校验）：

| 测试集 | 通过数 | 说明 |
| --- | ---: | --- |
| 桌宠核心回归 | 443/464 (95.5%) | 覆盖闲聊、活动启停切换、商店查询、截屏、回忆、回执、点击和英文 |
| L0–L6 长对话分层 | 138/140 (98.6%) | 未压缩（L0–L2）60/60，压缩含提要与日记（L3–L6）78/80，已知答案时乱发 `[recall]` 为 0/56 |
| 长上下文专项 | 129/145 (89.0%) | 155 题中排除 10 条未注入日记的无效题面，覆盖长距改口、检索失败与手动中断活动等场景 |
| **合计** | **710/749 (94.8%)** | C# 协议校验通过 746/749 |

另有 80 题旧验证集风格抽检，C# 协议通过 `80/80`。完整分项和 GGUF 量化对照见 [evaluation.json](./evaluation.json) 和 [loss-report.json](./loss-report.json)。

## 已知不足

- **萝莉斯犯错也是很正常的嘛**（偶尔会算错账，或英文回复里带出几个中文字，48 道英文测试题里约 5 题）。
- **贪心解码下偶发复读**：`temperature=0` 时极少数长科普回答会原地重复。日常聊天开常规采样并加一点重复惩罚（`temperature=0.7`、`top_p=0.9`、`repeat_penalty=1.08` 或 `frequency_penalty=0.2`、`max_tokens=512`）即可避开。
- **看图与游戏操作**：本仓库完整保留了原版 Qwen4 的视觉权重，既可以让宿主配单独的视觉模型把画面转成文字，也可以直接给模型发图少走一轮视觉模型（GGUF 版提供可选的 `mmproj-ChatVPet-qw4-96e-v2-F16.gguf`）。查价、购买、喂食等游戏操作仍建议交给独立的工具调用模型处理，ChatVPet 专心负责对白和发意图标签。

## 使用说明

使用支持 `Qwen4MoeForConditionalGeneration` 的 Transformers 环境加载本目录即可。对话的第一条 `system` 消息填入仓库里的 [system_prompt.txt](./system_prompt.txt)，多轮聊天时把之前的玩家消息和萝莉斯带首行标签的完整回复一起传回。

回复示例（玩家让萝莉斯停下学习、切换去打游戏）：

```text
[delegate][expression:cheerful]
好呀，我先把学习停下，这就切到游戏界面。
```

接入《虚拟桌宠模拟器》时，在插件设置里勾选“使用 ChatVPet 专用提示词”，处理库和插件源码见 [LorisYounger/ChatVPet](https://github.com/LorisYounger/ChatVPet)。

## 数据来源与许可

- **训练数据**：来自玩家授权收集的对话数据与项目内构造的协议样本，不提供公开下载，详见 [训练协议](https://github.com/LorisYounger/ChatVPet/blob/main/TrainingProtocol.md)。
- **模型许可**：基于 Qwen4 微调，随仓库采用 [Apache 2.0](./LICENSE)。
