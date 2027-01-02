namespace Lcf100Dt.Map
{
    /// <summary>
    /// 车载输出屏蔽接口（为“新旧信号系统转换”功能预留）。
    ///
    /// 默认不屏蔽，LCF100-DT 读取真实驾驶室/手柄输入并按原有逻辑写入 ATS 手柄（AtsHandles）。
    /// 其他插件可调用 <see cref="Enable"/> 进入屏蔽状态：LCF100-DT 不再采纳车辆侧驾驶室激活
    /// 与司机手柄输入（按“驾驶室未激活、手柄 N+EB”处理），同时停止写入 AtsHandles，
    /// 轨旁通信无效化、PSD 控制单元不动作；调用 <see cref="Disable"/> 恢复。
    ///
    /// 屏蔽期间 LCF100-DT 的行为：
    ///   - 输入屏蔽：驾驶室按“未激活”、手柄按“N+EB”处理（牵引 N、换向 N、制动 EB、
    ///     定速不由旧 ATP 干预）；实际 BVE 钥匙/手柄不被改写，车辆侧示例的控制/按钮照常工作；
    ///   - 因驾驶室未激活，ATP 未就绪：自检复位/等待（不闪故障灯）、目标 0、实际速度针 0、
    ///     运行/零目标/超速/蜂鸣/码有效灯关闭，不产生超速/常用制动/紧急制动；
    ///   - 不再写入 AtsHandles（牵引切除、常用/紧急制动等干预及恢复司机手柄均不执行）；
    ///   - 进入屏蔽时不主动清零面板/停蜂鸣/改写手柄；面板 300–312 与蜂鸣声音仍按屏蔽后的
    ///     内部状态（未就绪）继续输出；模式选择开关切换音照常播放；
    ///   - 轨旁通信无效化：MAP 复位 PSD 模拟为空闲，PSD 不开/关，`PsdInterface` / `LcfDoorInterface`
    ///     发布默认值，信号补丁不输出 0/0 占用；解除后按停准与车门状态恢复联动；
    ///   - 车辆侧示例的面板/文本输出停止：`ats313` 写 0、`LeverText` 去掉激活状态、`AssistantText` 清空；
    ///     示例的按钮/控制逻辑与提示音（含被拒绝的按压/释放音）照常工作；
    ///   - 解除屏蔽后恢复真实输入与 AtsHandles 写入；若实际驾驶室已激活且换向在前位，
    ///     自检需重新进行（默认 20 s），通过后才重新具备防护能力。
    ///
    /// 约定由“新旧信号系统转换”控制插件统一开关；本接口为静态全局状态、线程安全。
    /// </summary>
    public static class LcfOutputMaskInterface
    {
        private static volatile bool outputMasked;

        /// <summary>当前是否启用了车载输出屏蔽（输入按未激活/N+EB、不写 AtsHandles、轨旁通信无效化）。</summary>
        public static bool IsOutputMasked => outputMasked;

        /// <summary>启用输出屏蔽：输入按未激活/N+EB、停止写 AtsHandles，并使轨旁通信无效化。</summary>
        public static void Enable()
        {
            outputMasked = true;
        }

        /// <summary>关闭输出屏蔽：恢复真实输入、AtsHandles 写入与轨旁通信/PSD 联动。</summary>
        public static void Disable()
        {
            outputMasked = false;
        }

        /// <summary>设置输出屏蔽状态。</summary>
        public static void SetOutputMasked(bool masked)
        {
            outputMasked = masked;
        }

        /// <summary>清除输出屏蔽（场景关闭时调用）。</summary>
        public static void Reset()
        {
            outputMasked = false;
        }
    }
}
