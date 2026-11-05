using System;
using System.Threading;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Core;

/// <summary>
/// 单实例门禁。
///
/// 名称固定为 <c>Global\ThemeSwitcher_SingleInstance_8F3A2E</c>，与新旧版本一致，
/// 这样从旧版升级过来的用户不会出现「新旧各起一个托盘」的情况。
///
/// 为什么单独抽成一个类：这段逻辑原来内联在 <c>Program.Main</c> 里，
/// 只能靠「真的启动两次」来验证，而真实启动会创建托盘图标、写日志、读配置。
/// 抽出来之后可以用**一个可指定的互斥体名**在进程内反复验证：
///   1. 第一次能拿到；
///   2. 第二个拿不到（重复启动应被挡住）；
///   3. 释放之后又能拿到（正常退出不留残留）。
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    /// <summary>正式名称，不可随意修改：改了就接替不了旧版实例。</summary>
    public const string DefaultName = @"Global\ThemeSwitcher_SingleInstance_8F3A2E";

    private Mutex? _mutex;
    private readonly bool _acquired;

    private SingleInstanceGuard(Mutex? mutex, bool acquired)
    {
        _mutex = mutex;
        _acquired = acquired;
    }

    /// <summary>当前实例是否拿到了独占权。为 false 表示已有别的实例在跑。</summary>
    public bool IsFirstInstance => _acquired;

    /// <summary>尝试获取单实例权。拿不到也不抛异常，由调用方决定如何退出。</summary>
    public static SingleInstanceGuard Acquire(string name = DefaultName)
    {
        try
        {
            // initiallyOwned 必须为 false：
            // 用 true 时，如果互斥体已存在，构造函数**不会**取得所有权，
            // createdNew 也会是 false，但语义上很容易被误读成「拿到了」。
            // 这里改用 createdNew 显式判断，避免那个歧义。
            var mutex = new Mutex(initiallyOwned: false, name, out bool createdNew);

            if (createdNew)
            {
                return new SingleInstanceGuard(mutex, acquired: true);
            }

            // 已存在同名互斥体：说明另一个实例还活着。
            // 拿不到就释放句柄，什么都不留。
            mutex.Dispose();
            return new SingleInstanceGuard(null, acquired: false);
        }
        catch (Exception ex)
        {
            // 互斥体创建失败（权限、会话隔离等）时**不能**阻断启动：
            // 托盘工具起不来比多开一个图标糟得多。退化为「当作首个实例」。
            Logger.Warn("单实例互斥体不可用，按首个实例继续: " + ex.Message);
            return new SingleInstanceGuard(null, acquired: true);
        }
    }

    public void Dispose()
    {
        _mutex?.Dispose();
        _mutex = null;
    }
}
