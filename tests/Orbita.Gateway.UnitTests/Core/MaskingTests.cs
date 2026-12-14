using System.Diagnostics;
using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Features;
using Orbita.Gateway.Core.Masking;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Routing;

namespace Orbita.Gateway.UnitTests.Core;

public class MaskingTests
{
    /// <summary>CPF sintético com dígitos verificadores válidos (nunca dado real), gerado a partir de nove dígitos.</summary>
    internal static string Cpf(int seed, bool formatted = true)
    {
        var d = new int[11];
        var n = (seed * 7919 + 123456789) % 1_000_000_000;
        for (var i = 8; i >= 0; i--) { d[i] = n % 10; n /= 10; }
        if (d.Distinct().Count() == 1) d[0] = (d[0] + 1) % 10;
        for (var k = 9; k <= 10; k++)
        {
            var sum = 0;
            for (var i = 0; i < k; i++) sum += d[i] * (k + 1 - i);
            var r = sum * 10 % 11;
            d[k] = r == 10 ? 0 : r;
        }
        var digits = string.Concat(d);
        return formatted ? $"{digits[..3]}.{digits[3..6]}.{digits[6..9]}-{digits[9..]}" : digits;
    }

    private static (string Text, MaskSession Session) Mask(string input, bool secrets = true)
    {
        var session = new MaskSession();
        return (PiiMasker.Mask(input, session, secrets), session);
    }

    // ---- CPF

    [Fact]
    public void Generated_test_cpfs_have_valid_check_digits() =>
        Assert.All(Enumerable.Range(1, 50), seed => Assert.True(CpfValidator.IsValid(Cpf(seed, formatted: false))));

    [Fact]
    public void Formatted_cpf_with_invalid_check_digits_is_masked()
    {
        var (text, session) = Mask("CPF 123.456.789-00 ok");
        Assert.Equal("CPF [CPF_1] ok", text);
        Assert.Equal(1, session.Counts[MaskTypes.Cpf]);
    }

    [Fact]
    public void Digits_only_cpf_with_valid_check_digits_is_masked()
    {
        var cpf = Cpf(3, formatted: false);
        Assert.Equal("[CPF_1]", Mask(cpf).Text);
    }

    [Fact]
    public void Digits_only_cpf_with_invalid_check_digits_is_not_masked()
    {
        var (text, session) = Mask("12345678900");
        Assert.Equal("12345678900", text);
        Assert.False(session.HasEntries);
    }

    [Fact]
    public void Eleven_equal_digits_are_not_a_cpf() => Assert.Equal("11111111111", Mask("11111111111").Text);

    [Theory]
    [InlineData("529982247250")] // 12 dígitos
    [InlineData("1529982247253")] // 13 dígitos
    public void A_longer_digit_run_is_not_read_as_a_cpf(string run) => Assert.Equal(run, Mask(run).Text);

    [Fact]
    public void Check_digit_validator_rejects_wrong_length_and_non_digits()
    {
        Assert.False(CpfValidator.IsValid("5299822472"));
        Assert.False(CpfValidator.IsValid("5299822472a"));
    }

    // ---- e-mail e sessão

    [Fact]
    public void Email_is_masked_and_the_same_value_reuses_the_token()
    {
        var (text, session) = Mask("a@example.com, b@example.com, a@example.com");
        Assert.Equal("[EMAIL_1], [EMAIL_2], [EMAIL_1]", text);
        Assert.Equal(3, session.Counts[MaskTypes.Email]); // por aparição
    }

    [Theory]
    [InlineData("joão@example.com", "[EMAIL_1]")]
    [InlineData("conceição.silva@example.com", "[EMAIL_1]")]
    [InlineData("escreva para ana+teste@exemplo.com.br agora", "escreva para [EMAIL_1] agora")]
    public void Email_with_accented_local_part_is_masked_whole(string input, string expected)
    {
        var (text, _) = Mask(input);
        Assert.Equal(expected, text);
        Assert.DoesNotContain("jo", text.Replace("joão", ""), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("x123.456.789-00", "x[CPF_1]")]
    [InlineData("123.456.789-001", "[CPF_1]1")]
    [InlineData("CPF:123.456.789-00.", "CPF:[CPF_1].")]
    public void Formatted_cpf_is_masked_even_glued_to_letters_or_digits(string input, string expected)
    {
        var (text, session) = Mask(input);
        Assert.Equal(expected, text);
        Assert.Equal(1, session.Counts[MaskTypes.Cpf]);
    }

    [Fact]
    public void Text_without_personal_data_is_unchanged()
    {
        var (text, session) = Mask("Resumo da ata de 12/03: aprovado o orçamento de R$ 1.500,00.");
        Assert.Equal("Resumo da ata de 12/03: aprovado o orçamento de R$ 1.500,00.", text);
        Assert.Empty(session.Counts);
    }

    [Fact]
    public void Tokens_are_numbered_per_type_across_messages_of_the_same_session()
    {
        var session = new MaskSession();
        var a = PiiMasker.Mask("x@example.com e " + Cpf(1), session, true);
        var b = PiiMasker.Mask("y@example.com e " + Cpf(1), session, true);
        Assert.Equal("[EMAIL_1] e [CPF_1]", a);
        Assert.Equal("[EMAIL_2] e [CPF_1]", b);
    }

    [Fact]
    public void Two_sessions_do_not_share_tokens()
    {
        var one = new MaskSession();
        var two = new MaskSession();
        PiiMasker.Mask(Cpf(1), one, true);
        PiiMasker.Mask(Cpf(2), two, true);
        Assert.Equal(Cpf(2), two.Restore("[CPF_1]"));
        Assert.Equal(Cpf(1), one.Restore("[CPF_1]"));
    }

    [Fact]
    public void Restore_does_not_confuse_tokens_that_are_prefixes_of_each_other()
    {
        var session = new MaskSession();
        var values = Enumerable.Range(1, 10).Select(i => $"u{i}@example.com").ToList();
        foreach (var v in values) PiiMasker.Mask(v, session, true);

        Assert.Equal($"{values[0]} e {values[9]}", session.Restore("[EMAIL_1] e [EMAIL_10]"));
    }

    [Fact]
    public void Restore_leaves_unknown_tokens_as_they_came()
    {
        var session = new MaskSession();
        PiiMasker.Mask(Cpf(1), session, true);
        Assert.Equal("[CPF_9] e " + Cpf(1), session.Restore("[CPF_9] e [CPF_1]"));
    }

    // ---- segredos

    [Fact]
    public void The_four_secret_types_are_masked_and_keep_the_password_field_name()
    {
        var input = "AKIAIOSFODNN7EXAMPLE sk-abcdefghijklmnopqrstuvwx password=hunter2 "
                    + "-----BEGIN RSA PRIVATE KEY-----\nMIIabc\nMIIdef\n-----END RSA PRIVATE KEY-----";
        var (text, session) = Mask(input);

        Assert.Equal("[AWS_KEY_1] [API_KEY_1] password=[PASSWORD_1] [PRIVATE_KEY_1]", text);
        Assert.Equal(1, session.Counts[MaskTypes.AwsKey]);
        Assert.Equal(1, session.Counts[MaskTypes.PrivateKey]);
    }

    [Fact]
    public void A_private_key_block_without_end_is_masked_to_the_end_of_the_text()
    {
        var (text, _) = Mask("antes -----BEGIN PRIVATE KEY-----\nMIIsegredo\nmais linhas");
        Assert.Equal("antes [PRIVATE_KEY_1]", text);
    }

    [Theory]
    [InlineData("sk-curto")]
    [InlineData("AKIA123")]
    [InlineData("a palavra password sem sinal")]
    public void Text_that_only_looks_like_a_secret_is_left_alone(string input) => Assert.Equal(input, Mask(input).Text);

    [Fact]
    public void With_secret_masking_off_only_secrets_pass_and_pii_is_still_masked()
    {
        var (text, session) = Mask($"password=hunter2 {Cpf(1)} a@example.com", secrets: false);
        Assert.Equal("password=hunter2 [CPF_1] [EMAIL_1]", text);
        Assert.False(session.Counts.ContainsKey(MaskTypes.Password));
    }

    [Fact]
    public void A_password_value_that_is_already_a_token_is_not_masked_twice()
    {
        var (text, _) = Mask("password=sk-abcdefghijklmnopqrstuvwx");
        Assert.Equal("password=[API_KEY_1]", text);
    }

    [Theory]
    [InlineData("a@")]
    [InlineData("-----BEGIN PRIVATE KEY-----")]
    public void Hostile_repetitive_text_finishes_within_the_time_limit(string unit)
    {
        var text = string.Concat(Enumerable.Repeat(unit, 100_000));
        var watch = Stopwatch.StartNew();
        var masked = Mask(text).Text;
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"levou {watch.Elapsed}");
        Assert.DoesNotContain("-----BEGIN PRIVATE KEY-----", masked);
    }

    // ---- passos

    private sealed class Flags(bool secrets) : IFeatureFlags
    {
        public ValueTask<bool> IsEnabledAsync(Feature feature, CancellationToken ct = default) => ValueTask.FromResult(feature != Feature.SecretMasking || secrets);
    }

    private static RequestContext Context(params ChatMessage[] messages) =>
        new("req_1", new Caller("vertice", "sub-1", null), new MessageRequest { Messages = messages });

    [Fact]
    public async Task Masking_step_masks_system_user_and_assistant_messages_and_fills_the_session()
    {
        var context = Context(
            new ChatMessage(ChatRole.System, "Contato: gestor@example.com"),
            new ChatMessage(ChatRole.Assistant, $"Já anotei o CPF {Cpf(1)}"),
            new ChatMessage(ChatRole.User, $"O CPF é {Cpf(1)}"));

        var error = await new MaskingStep(new Flags(true)).ExecuteAsync(context, default);

        Assert.Null(error);
        Assert.Equal(["Contato: [EMAIL_1]", "Já anotei o CPF [CPF_1]", "O CPF é [CPF_1]"], context.Request.Messages.Select(m => m.Text));
        Assert.Equal(2, context.Masking!.Counts[MaskTypes.Cpf]);
    }

    [Fact]
    public async Task Same_history_sent_twice_gets_the_same_tokens()
    {
        string[] Run()
        {
            var c = Context(new ChatMessage(ChatRole.Assistant, $"CPF {Cpf(4)}"), new ChatMessage(ChatRole.User, $"{Cpf(5)} e {Cpf(4)}"));
            new MaskingStep(new Flags(true)).ExecuteAsync(c, default).GetAwaiter().GetResult();
            return c.Request.Messages.Select(m => m.Text).ToArray();
        }

        Assert.Equal(Run(), Run());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_estimator_reads_the_masked_text()
    {
        var email = "u" + new string('x', 30) + "@example.com"; // 43 caracteres
        var context = Context(new ChatMessage(ChatRole.User, new string('a', 2990) + " " + email));

        await new MaskingStep(new Flags(true)).ExecuteAsync(context, default);

        // 2.990 + espaço + "[EMAIL_1]" (9) = 3.000 caracteres.
        Assert.Equal(1000, TokenEstimator.Estimate(context.Request.Messages, 3));
    }

    [Fact]
    public async Task Restore_step_swaps_tokens_in_the_response_text()
    {
        var context = Context(new ChatMessage(ChatRole.User, $"CPF {Cpf(1)}"));
        await new MaskingStep(new Flags(true)).ExecuteAsync(context, default);
        context.Response = new ChatResponse(new ChatMessage(ChatRole.Assistant, "O CPF [CPF_1] e [CPF_7]"));

        await new RestoreStep().ExecuteAsync(context, default);

        Assert.Equal($"O CPF {Cpf(1)} e [CPF_7]", context.Response.Text);
    }

    [Fact]
    public async Task Restore_step_without_a_mask_map_changes_nothing()
    {
        var context = Context(new ChatMessage(ChatRole.User, "oi"));
        context.Response = new ChatResponse(new ChatMessage(ChatRole.Assistant, "[CPF_1]"));
        await new RestoreStep().ExecuteAsync(context, default);
        Assert.Equal("[CPF_1]", context.Response.Text);
    }
}
