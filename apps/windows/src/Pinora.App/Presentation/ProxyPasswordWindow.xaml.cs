using System;
using System.Threading.Tasks;
using System.Windows;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal partial class ProxyPasswordWindow : Window
{
    internal bool Applied { get; private set; }

    internal ProxyPasswordWindow(ManualProxy proxy) : this(proxy, proxy.SavePassword, proxy.ForgetPassword) { }

    internal ProxyPasswordWindow(ManualProxy proxy, Action<string> save, Action forget, Func<string, bool>? confirm = null)
    {
        if (!proxy.UsesPassword) throw new ArgumentException();
        InitializeComponent();
        DialogLayout.Track(this);
        Title = Ui.Chinese ? "HTTPS 代理密码" : "HTTPS proxy password";
        Target.Text = $"https://{proxy.Address.Host}:{proxy.Address.Port}\n" +
            (Ui.Chinese ? $"账户：{proxy.User}" : $"Account: {proxy.User}");
        Notice.Text = Ui.Chinese
            ? "仅管理此代理和账户在 Windows 凭据管理器中的密码。保存或删除立即生效，取消设置不会撤销。这里不会保存网络草稿。"
            : "Manage this account’s password for this proxy in Windows Credential Manager. Changes apply immediately, even if you cancel Settings. Your network draft stays unsaved.";
        SecretLabel.Text = Ui.Chinese ? "新密码" : "New password";
        SaveButton.Content = Ui.Chinese ? "保存密码…" : "Save password…";
        ForgetButton.Content = Ui.Chinese ? "删除密码…" : "Delete password…";
        SaveButton.Click += async (_, _) => await Apply(false);
        ForgetButton.Click += async (_, _) => await Apply(true);
        Closing += (_, e) => e.Cancel = !IsEnabled;
        Closed += (_, _) => Secret.Clear();

        async Task Apply(bool remove)
        {
            if (!IsEnabled || Applied) return;
            Action write = forget;
            if (!remove)
            {
                string password = Secret.Password;
                try { ManualProxy.ValidatePassword(password); }
                catch (ArgumentException)
                {
                    Status.Text = Ui.Chinese ? "密码不能为空或含控制字符，UTF-8 编码最多 2560 字节。"
                        : "Enter a nonempty password without control characters, up to 2560 bytes in UTF-8.";
                    Secret.Focus();
                    return;
                }
                write = () => save(password);
            }
            string question = remove
                ? Ui.Chinese ? "立即删除此账户的代理密码？" : "Delete this account’s proxy password now?"
                : Ui.Chinese ? "立即保存此代理密码，替换已有密码？" : "Save this proxy password now, replacing any existing password?";
            string prompt = $"{Target.Text}\n\n{question}";
            if (!(confirm?.Invoke(prompt) ?? MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo,
                    MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)) return;

            IsEnabled = false;
            try
            {
                await Task.Run(write);
                Applied = true;
            }
            catch (Exception e) when (RemoteProxyStore.IsStorageError(e))
            {
                Status.Text = Ui.Chinese ? "操作失败，请检查 Windows 凭据管理器。" : "Operation failed. Check Windows Credential Manager.";
            }
            finally
            {
                Secret.Clear();
                IsEnabled = true;
            }
            if (Applied) Close();
            else Secret.Focus();
        }
    }
}
