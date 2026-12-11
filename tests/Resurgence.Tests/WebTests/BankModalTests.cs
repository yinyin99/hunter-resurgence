using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Resurgence.Services;
using Resurgence.Services.Mocks;
using Resurgence.Ui.Modals;

namespace Resurgence.Tests.WebTests;

public sealed class BankModalTests : UiContext
{
    /// <summary>A bank whose payment stays open until the test lets it end.</summary>
    sealed class SlowBank : IBankService
    {
        readonly MockBankService inner = new(new MockWalletState());
        public readonly TaskCompletionSource Payment = new();
        public int Buys;
        public Task<BankCatalog> CatalogAsync() => inner.CatalogAsync();
        public Task<BankCode?> CheckCodeAsync(string code) => inner.CheckCodeAsync(code);
        public Task<Result> RedeemAsync(string code) => inner.RedeemAsync(code);
        public async Task<Result> BuyAsync(string kind, int index, bool gift = false, string? code = null) { Buys++; await Payment.Task; return Result.Success; }
        public Task<BankTransaction> VerifyTransactionAsync(string reference) => inner.VerifyTransactionAsync(reference);
        public Task<string?> OfferwallUrlAsync() => inner.OfferwallUrlAsync();
    }

    [Fact]
    public async Task AClickWhileAPaymentRunsStartsNoSecondPayment()
    {
        var bank = new SlowBank();
        Services.AddSingleton<IBankService>(bank);
        var cut = Render<BankModal>(p => p.Add(b => b.Tab, "ems"));

        Click(cut, ".pack .buy");
        Assert.True(cut.Find(".pack .buy").HasAttribute("disabled"));
        Click(cut, ".pack .buy");

        Assert.Equal(1, bank.Buys);
        // ended on the renderer's thread, the payment's continuation (it waits there) and the render run before this returns;
        // ended on the test's, they would wait for a free pool thread, which a busy test run may not give within a WaitForAssertion
        await cut.InvokeAsync(bank.Payment.SetResult);
        Assert.Single(cut.FindAll(".done"));
        Assert.False(cut.Find(".pack .buy").HasAttribute("disabled"));
    }
}
