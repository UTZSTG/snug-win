# SnugWin 虚拟屏问题跟踪与回归计划

依据公开源码整理。以下为待验证的缺陷和验收条件。

## P1　横屏建屏失败与驱动编号复用

- [ ] 横屏多模式请求超时后，后续竖屏创建可能受影响。用模拟驱动对照单模式与多模式，单模式实验限制为一次 Add，禁止在结果不明时继续换号。保留其他环境的横屏支持。
- [ ] 核查 [virtual-display-rs v0.3.1 的 add](https://github.com/MolotovCherry/virtual-display-rs/blob/v0.3.1/virtual-display-driver/src/monitor_listener.rs#L115-L143) 和 [create_monitor](https://github.com/MolotovCherry/virtual-display-rs/blob/v0.3.1/virtual-display-driver/src/context.rs#L122-L194)。先登记编号后调用创建函数，调用方没有处理返回状态。需在创建或到达明确失败时撤销本次预留，保留其他输出。成功后枚举迟到应单独处理。

## P2　间歇建屏失败与通知裁切

- [ ] 测试连续重连、快速断连和应用重开。区分无目标、身份待定和明确拒绝。同屏只允许一个在途请求，不凭编号撤屏。相关讨论见 nicocart/snug-win#12。
- [ ] 检查撤屏后 Windows 通知横幅可能出现的裁切。比较可见横幅与其所在屏幕的 DPI，排除隐藏窗口和切换期间的瞬态偏差。仅提示持续异常，不读取通知内容，不自动重启系统进程。

## P3　归属与诊断

- [ ] 为已确认归属记录补充老化策略。过期不得增加移除权限，未决与移除中的记录单独保留。
- [ ] 在建屏异常日志中保留阶段、异常类型与调用栈，避免记录本地路径或窗口内容。
- [ ] 单独量测串行队列等待与执行耗时，合并重复刷新，验证任务顺序和断连取消。

分辨率窗口初始化与下拉编辑中断已有上游记录，见 nicocart/snug-win#13、nicocart/snug-win#14。
