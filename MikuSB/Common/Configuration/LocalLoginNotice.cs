namespace MikuSB.Configuration;

/// <summary>Read-only copy shared by the offline launcher and the loopback notice page.</summary>
public static class LocalLoginNotice
{
    public const string Title = "本地登录说明";
    public const string Intro = "这是 MikuSB 本地测试环境的占位说明，不能替代游戏官方的用户协议或隐私政策。";
    public const string Account = "仅使用本地测试账号，勿输入正式账号或密码。";
    public const string Browser = "若出现连接重置（-101）或证书错误（-202），说明协议页未能加载。";
    public const string Consent = "请查阅官方条款后自行决定是否继续。启动器不会替你确认协议，也不会记录你的选择。";
    public const string Text = Title + "\n\n" + Intro + "\n\n" + Account + "\n\n" + Browser + "\n\n" + Consent;
}
