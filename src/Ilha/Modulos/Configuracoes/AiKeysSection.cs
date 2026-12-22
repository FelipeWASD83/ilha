using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Ilha.Configuracoes;

namespace Ilha;

/// <summary>
/// The "AI keys" section: a card for OpenAI and one for Anthropic, to paste, test and remove a key. It was a screen of the
/// AI chat until 4.7.0. What is typed here goes straight to Credential Manager and the box is emptied: a key never touches
/// the config, the log or the screen again.
/// </summary>
internal sealed partial class JanelaDeConfiguracoes
{
    private const int RemoveAgainMs = 4000;
    private static readonly Color ErrorText = Color.FromArgb(185, 28, 28);

    private sealed class KeyCard
    {
        public required string Side, Name;
        public required TextBox Box;
        public required Label State, Result;
        public required Button Test, Remove;
        /// <summary>When Remove was clicked once: a second click soon after removes the key.</summary>
        public long RemoveAsked;
        /// <summary>Grows with every test, new key and removal: an answer that arrives after another one started is old.</summary>
        public int Round;
    }

    private readonly List<KeyCard> _keyCards = new();
    private readonly CancellationTokenSource _closing = new();

    private Panel BuildAiKeys()
    {
        var (s, col) = NovaSecao(Lang.T("Chaves de IA", "AI keys"), Lang.T(
            "Servem para o tradutor: texto longo vai para uma IA, texto curto vai pelo Google e não precisa de chave. Basta uma destas. " +
            "Com as duas, uma assume quando a outra fica sem crédito.",
            "They are for the translator: long texts go to an AI, short ones go through Google and need no key. One of these is enough. " +
            "With both, one takes over when the other runs out of credit."));
        foreach (var (side, name) in AiKeys.Providers) AddKeyCard(col, side, name);
        col.Controls.Add(Descricao(Lang.T(
            "Ficam só no Gerenciador de Credenciais do Windows (Ilha/openai e Ilha/anthropic). A ilha nunca mostra uma chave nem grava em arquivo.",
            "They are kept only in Windows Credential Manager (Ilha/openai and Ilha/anthropic). Ilha never shows a key nor writes one to a file."), 6));
        return s;
    }

    private void AddKeyCard(FlowLayoutPanel col, string side, string name)
    {
        var card = NewCard();
        var state = new Label { AutoSize = true, ForeColor = Secundario, Font = _fontePequena, Margin = new Padding(0, 0, 0, 4), UseMnemonic = false };
        var box = new TextBox { Width = 400, UseSystemPasswordChar = true, AccessibleName = Lang.T("Chave da ", "Key for ") + name };
        var result = new Label { AutoSize = true, MaximumSize = new Size(580, 0), Font = _fontePequena, Margin = new Padding(0, 2, 0, 2), UseMnemonic = false };
        KeyCard k = null!;
        var save = BotaoSimples(Lang.T("Salvar chave", "Save key"), (_, _) => SaveKey(k));
        var test = BotaoSimples(Lang.T("Testar", "Test"), (_, _) => TestKey(k));
        var remove = BotaoSimples(Lang.T("Remover", "Remove"), (_, _) => RemoveKey(k));
        k = new KeyCard { Side = side, Name = name, Box = box, State = state, Result = result, Test = test, Remove = remove };
        box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveKey(k); } };
        card.Controls.Add(new Label { Text = name, Font = _fonteForte, AutoSize = true, Margin = Padding.Empty, UseMnemonic = false });
        card.Controls.Add(state);
        card.Controls.Add(Fileira(box, save));
        card.Controls.Add(Fileira(test, remove));
        card.Controls.Add(result);
        col.Controls.Add(card);
        _keyCards.Add(k);
        ShowKey(k);
    }

    private void ShowKey(KeyCard k, string result = "", bool error = false)
    {
        bool stored = _keys.Stored(k.Side);
        k.State.Text = stored ? Lang.T("Chave salva", "Key saved") : Lang.T("Nenhuma chave salva", "No key saved");
        k.Box.PlaceholderText = stored ? Lang.T("Cole outra para trocar", "Paste another one to replace it") : Lang.T("Cole a chave aqui", "Paste the key here");
        k.Test.Enabled = k.Remove.Enabled = stored;
        k.Result.Text = result;
        k.Result.ForeColor = error ? ErrorText : Secundario;
        k.Result.Visible = result.Length > 0;
    }

    private void SaveKey(KeyCard k)
    {
        if (StoreKey(k)) TestKey(k);
    }

    /// <summary>Stores what is in the box. False when it is not a key or Windows refused it: the card says why and the box keeps the text.</summary>
    private bool StoreKey(KeyCard k)
    {
        string? key = AiKeys.Clean(k.Box.Text);
        if (key == null)
        {
            ShowKey(k, Lang.T("Isso não parece uma chave de API. Cole a chave inteira.", "That doesn't look like an API key. Paste the whole key."), error: true);
            return false;
        }
        if (!_keys.Store(k.Side, key))
        {
            ShowKey(k, Lang.T("Não consegui gravar a chave no Gerenciador de Credenciais.", "Couldn't save the key to Credential Manager."), error: true);
            return false;
        }
        // nothing left to bring it back: neither the box nor its undo
        k.Box.Clear();
        k.Box.ClearUndo();
        k.RemoveAsked = 0;
        k.Round++;
        ShowKey(k);
        return true;
    }

    private async void TestKey(KeyCard k)
    {
        int round = ++k.Round;
        ShowKey(k, Lang.T("Testando a chave…", "Testing the key…"));
        k.Test.Enabled = false;
        bool ok;
        string text;
        try { (ok, text) = await _keys.Test(k.Side, _closing.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { (ok, text) = (false, Lang.T($"O teste falhou ({e.GetType().Name}).", $"The test failed ({e.GetType().Name}).")); }
        if (!IsDisposed && round == k.Round) ShowKey(k, text, error: !ok);
    }

    private void RemoveKey(KeyCard k)
    {
        long now = Environment.TickCount64;
        if (k.RemoveAsked == 0 || now - k.RemoveAsked > RemoveAgainMs)
        {
            k.RemoveAsked = now;
            k.Round++;
            ShowKey(k, Lang.T($"Clique de novo em Remover para tirar a chave da {k.Name}.", $"Click Remove again to take the {k.Name} key out."));
            return;
        }
        k.RemoveAsked = 0;
        k.Round++;
        _keys.Remove(k.Side);
        ShowKey(k, Lang.T("Chave removida.", "Key removed."));
    }

    /// <summary>A key pasted and not stored yet: closing the window asks about it like about any other change.</summary>
    internal bool KeyTyped => _keyCards.Any(k => k.Box.TextLength > 0);

    /// <summary>The window's own Save takes the keys typed along. False when one was refused: its section comes to the front.</summary>
    private bool StoreTypedKeys()
    {
        KeyCard? refused = null;
        foreach (var k in _keyCards.Where(k => k.Box.TextLength > 0))
        {
            if (StoreKey(k)) TestKey(k);
            else refused ??= k;
        }
        if (refused == null) return true;
        ShowAiKeys();
        refused.Box.Select();
        return false;
    }

    private void ShowAiKeys() => Escolher(_secoes.FindIndex(x => x.Secao == _aiKeysPanel));

    // ------------------------------------------------------------------ tests

    internal bool OnAiKeys => _secoes.Any(x => x.Secao == _aiKeysPanel && x.Botao.BackColor == Fundo);
    internal void PasteKey(string side, string text) => Card(side).Box.Text = text;
    internal void PressSaveKey(string side) => SaveKey(Card(side));
    internal void PressTestKey(string side) => TestKey(Card(side));
    internal void PressRemoveKey(string side) => RemoveKey(Card(side));
    /// <summary>As if the first click on Remove had been a while ago.</summary>
    internal void ForgetRemoveClick(string side) => Card(side).RemoveAsked -= RemoveAgainMs + 1;
    internal (string State, string Result, bool Error, string Typed, bool CanTest, bool CanRemove) KeyOnScreen(string side)
    {
        var k = Card(side);
        return (k.State.Text, k.Result.Text, k.Result.ForeColor == ErrorText, k.Box.Text, k.Test.Enabled, k.Remove.Enabled);
    }

    private KeyCard Card(string side) => _keyCards.First(k => k.Side == side);
}
