import { useEffect, useId, useMemo, useRef, useState } from "react";
import { Loader2, Plus, Search, Trash2, X } from "lucide-react";
import { ProviderIcon } from "@/components/ProviderIcon";
import {
  fetchProviderModels,
  forgetProviderModels,
  modelShapeError,
  removeProvider,
  saveProvider,
} from "@/lib/providers";
import type { AIProviderId, ProviderInfo, ProviderModel } from "@/lib/types";

const MAX_MODELS = 20;

interface Props {
  providers: ProviderInfo[];
  onClose: () => void;
  /** Called after any change is saved, so the page can reload providers and roles. */
  onChanged: () => Promise<void> | void;
}

/**
 * The "Model providers" dialog: the providers in use, each with its key and models, and
 * an "Add provider" picker for the rest. Every change is saved as soon as it is made.
 */
export function ModelProvidersDialog({ providers, onClose, onChanged }: Props) {
  const titleId = useId();
  const [pickerOpen, setPickerOpen] = useState(false);
  const [settingUp, setSettingUp] = useState<AIProviderId | null>(null);
  const closeRef = useRef<HTMLButtonElement>(null);
  // The Add provider button and its picker: a click in here is not a click outside the picker.
  const pickerAreaRef = useRef<HTMLDivElement>(null);

  const configured = providers.filter((p) => p.configured);
  const available = providers.filter((p) => !p.configured && p.id !== settingUp);
  const setupProvider = providers.find((p) => p.id === settingUp) ?? null;

  // Focus moves into the dialog and back to whatever opened it.
  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    closeRef.current?.focus();
    return () => opener?.focus();
  }, []);

  // Escape closes the picker first, then the dialog.
  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      if (e.key !== "Escape" || e.defaultPrevented) return;
      if (pickerOpen) setPickerOpen(false);
      else onClose();
    }
    document.addEventListener("keydown", onKey);
    return () => document.removeEventListener("keydown", onKey);
  }, [pickerOpen, onClose]);

  return (
    <div
      className="fixed inset-0 z-50 bg-black/60 backdrop-blur-xs flex items-start sm:items-center justify-center p-4 overflow-y-auto"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        className="w-full max-w-2xl editorial-surface rounded-2xl my-8"
      >
        <div className="flex items-center justify-between px-6 pt-5 pb-4">
          <h2 id={titleId} className="font-serif text-heading font-semibold text-ink">
            Model providers
          </h2>
          <button
            ref={closeRef}
            type="button"
            onClick={onClose}
            aria-label="Close"
            className="p-1.5 rounded-lg hover:bg-subtle text-ink-muted hover:text-ink cursor-pointer"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="px-6 pb-6 space-y-4">
          <div className="flex flex-col sm:flex-row sm:items-start justify-between gap-3">
            <div>
              <h3 className="text-body font-semibold text-ink">Configured providers</h3>
              <p className="text-body text-ink-secondary mt-0.5">
                Use models from other providers with your own API keys. Keys are encrypted
                and only used to call that provider.
              </p>
            </div>
            <div ref={pickerAreaRef} className="relative shrink-0">
              <button
                id="add-provider-button"
                type="button"
                aria-haspopup="listbox"
                aria-expanded={pickerOpen}
                onClick={() => setPickerOpen((o) => !o)}
                className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg border border-line-strong bg-canvas hover:bg-subtle text-label font-medium text-ink cursor-pointer"
              >
                <Plus className="w-4 h-4" />
                Add provider
              </button>
              {pickerOpen && (
                <ProviderPicker
                  areaRef={pickerAreaRef}
                  providers={available}
                  onPick={(id) => {
                    setSettingUp(id);
                    setPickerOpen(false);
                  }}
                  onDismiss={() => setPickerOpen(false)}
                />
              )}
            </div>
          </div>

          {setupProvider && (
            <SetupCard
              key={setupProvider.id}
              provider={setupProvider}
              onCancel={() => setSettingUp(null)}
              onSaved={async () => {
                await onChanged();
                setSettingUp(null);
              }}
            />
          )}

          {configured.length === 0 && !setupProvider ? (
            <p className="text-body text-ink-muted py-6 text-center border border-dashed border-line-strong rounded-xl">
              No providers yet. Choose <span className="font-medium text-ink">Add provider</span> to
              connect one with your API key.
            </p>
          ) : (
            <ul className="space-y-3">
              {configured.map((p) => (
                <li key={p.id}>
                  <ProviderCard provider={p} onChanged={onChanged} />
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>
    </div>
  );
}

/* ---------- Add provider picker ---------- */

function ProviderPicker({
  areaRef,
  providers,
  onPick,
  onDismiss,
}: {
  /** The picker and the button that toggles it; a mousedown outside this closes the picker. */
  areaRef: React.RefObject<HTMLDivElement | null>;
  providers: ProviderInfo[];
  onPick: (id: AIProviderId) => void;
  onDismiss: () => void;
}) {
  const listId = useId();
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);

  const matches = useMemo(() => {
    const q = query.trim().toLowerCase();
    return q
      ? providers.filter((p) => `${p.name} ${p.description}`.toLowerCase().includes(q))
      : providers;
  }, [providers, query]);
  const activeIndex = Math.min(active, Math.max(matches.length - 1, 0));

  // A click anywhere else closes the picker. The toggle button is left to its own onClick,
  // or a mousedown here would close the picker and the click would reopen it.
  useEffect(() => {
    function onDown(e: MouseEvent) {
      if (!areaRef.current?.contains(e.target as Node)) onDismiss();
    }
    document.addEventListener("mousedown", onDown);
    return () => document.removeEventListener("mousedown", onDown);
  }, [areaRef, onDismiss]);

  function onKeyDown(e: React.KeyboardEvent) {
    if (e.key === "ArrowDown") {
      e.preventDefault();
      setActive((activeIndex + 1) % Math.max(matches.length, 1));
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      setActive((activeIndex - 1 + matches.length) % Math.max(matches.length, 1));
    } else if (e.key === "Enter" && matches[activeIndex]) {
      e.preventDefault();
      onPick(matches[activeIndex].id);
    }
  }

  return (
    <div
      className="absolute right-0 top-full mt-2 z-10 w-[min(26rem,calc(100vw-4rem))] rounded-xl border border-line-strong bg-elevated shadow-xl overflow-hidden"
    >
      <div className="flex items-center gap-2 px-3 border-b border-line">
        <Search className="w-4 h-4 text-ink-muted shrink-0" />
        <input
          autoFocus
          type="text"
          role="combobox"
          aria-expanded="true"
          aria-controls={listId}
          aria-activedescendant={matches[activeIndex] ? `${listId}-${matches[activeIndex].id}` : undefined}
          aria-label="Search providers"
          placeholder="Search providers..."
          value={query}
          onChange={(e) => {
            setQuery(e.target.value);
            setActive(0);
          }}
          onKeyDown={onKeyDown}
          className="w-full py-2.5 bg-transparent text-label text-ink placeholder:text-ink-muted outline-none"
        />
      </div>
      <ul id={listId} role="listbox" className="max-h-80 overflow-y-auto p-1.5">
        {matches.length === 0 && (
          <li className="px-3 py-4 text-label text-ink-muted text-center">
            {providers.length === 0 ? "Every provider is already configured." : "No providers match."}
          </li>
        )}
        {matches.map((p, i) => (
          <li
            key={p.id}
            id={`${listId}-${p.id}`}
            role="option"
            aria-selected={i === activeIndex}
            onMouseEnter={() => setActive(i)}
            onMouseDown={(e) => e.preventDefault()}
            onClick={() => onPick(p.id)}
            className={`flex gap-3 px-3 py-2.5 rounded-lg cursor-pointer ${
              i === activeIndex ? "bg-subtle" : ""
            }`}
          >
            <ProviderIcon id={p.id} size={24} />
            <div className="min-w-0">
              <div className="text-label font-medium text-ink">{p.name}</div>
              <div className="text-label text-ink-secondary">{p.description}</div>
            </div>
          </li>
        ))}
      </ul>
    </div>
  );
}

/* ---------- Setting up a new provider ---------- */

function SetupCard({
  provider,
  onCancel,
  onSaved,
}: {
  provider: ProviderInfo;
  onCancel: () => void;
  onSaved: () => Promise<void>;
}) {
  const [apiKey, setApiKey] = useState("");
  const [models, setModels] = useState<string[]>(provider.suggestedModels);
  // Once the user edits the list, a newly loaded live list no longer replaces it.
  const [edited, setEdited] = useState(false);
  const [live, setLive] = useState<ProviderModel[]>([]);
  const [liveState, setLiveState] = useState<"idle" | "loading" | "ready" | "failed">("idle");
  const [liveError, setLiveError] = useState<string | null>(null);
  const loadedKey = useRef<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const isOpenRouter = provider.id === "openrouter";

  // OpenRouter's catalogue is public, so it loads right away; it is only for suggestions.
  useEffect(() => {
    if (!isOpenRouter) return;
    let active = true;
    fetchProviderModels(provider.id)
      .then((list) => {
        if (active) setLive(list.models);
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [isOpenRouter, provider.id]);

  /** Loads the models this key can use, and starts the list with the newest of them. */
  async function loadLatest() {
    const key = apiKey.trim();
    if (isOpenRouter || !key || key === loadedKey.current) return;
    loadedKey.current = key;
    setLiveState("loading");
    setLiveError(null);
    try {
      const list = await fetchProviderModels(provider.id, key);
      if (loadedKey.current !== key) return;
      setLive(list.models);
      setLiveState("ready");
      // The server picks the starting list: each role's model, then the newest.
      if (!edited) setModels(list.starting);
    } catch (err) {
      if (loadedKey.current !== key) return;
      loadedKey.current = null;
      setLiveState("failed");
      setLiveError((err as Error).message);
    }
  }

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (!apiKey.trim()) {
      setError("Paste an API key for this provider.");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await saveProvider(provider.id, { apiKey: apiKey.trim(), models });
      await onSaved();
    } catch (err) {
      setError((err as Error).message);
      setBusy(false);
    }
  }

  return (
    <form
      onSubmit={submit}
      className="rounded-xl border border-accent bg-canvas p-4 space-y-4"
      aria-label={`Set up ${provider.name}`}
    >
      <div className="flex items-start gap-3">
        <ProviderIcon id={provider.id} />
        <div>
          <div className="font-medium text-ink">{provider.name}</div>
          <div className="text-label text-ink-secondary">{provider.description}</div>
        </div>
      </div>

      <div>
        <label htmlFor={`setup-key-${provider.id}`} className="block text-label font-medium text-ink-secondary mb-1">
          API key
        </label>
        <input
          id={`setup-key-${provider.id}`}
          type="password"
          autoFocus
          autoComplete="off"
          value={apiKey}
          onChange={(e) => setApiKey(e.target.value)}
          onBlur={() => void loadLatest()}
          placeholder={`Paste your ${provider.name} API key`}
          className="w-full px-3 py-2 rounded-lg bg-surface border border-line-strong text-body font-mono text-ink"
        />
        {!isOpenRouter && (
          <p className="text-label mt-1.5 text-ink-muted" aria-live="polite">
            {liveState === "loading" ? (
              <span className="inline-flex items-center gap-1">
                <Loader2 className="w-3 h-3 animate-spin" /> Loading the latest models…
              </span>
            ) : liveState === "ready" ? (
              `${live.length} models available with this key. The newest are listed below.`
            ) : liveState === "failed" ? (
              <span style={{ color: "var(--status-danger)" }}>
                {liveError} You can still add {provider.name} with the models below.
              </span>
            ) : (
              "Paste a key to load the newest models it can use."
            )}
          </p>
        )}
      </div>

      <ModelList
        providerId={provider.id}
        models={models}
        available={live}
        onChange={(next) => {
          setModels(next);
          setEdited(true);
          return true;
        }}
      />

      {error && (
        <p role="alert" className="text-body" style={{ color: "var(--status-danger)" }}>
          {error}
        </p>
      )}

      <div className="flex justify-end gap-2">
        <button
          type="button"
          onClick={onCancel}
          className="px-3.5 py-2 rounded-lg text-label font-medium text-ink-secondary hover:bg-subtle cursor-pointer"
        >
          Cancel
        </button>
        <button
          type="submit"
          disabled={busy || models.length === 0}
          className="inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-accent hover:bg-accent-hover text-accent-fg text-label font-semibold cursor-pointer disabled:opacity-50"
        >
          {busy && <Loader2 className="w-4 h-4 animate-spin" />}
          Add {provider.name}
        </button>
      </div>
    </form>
  );
}

/* ---------- A configured provider ---------- */

function ProviderCard({
  provider,
  onChanged,
}: {
  provider: ProviderInfo;
  onChanged: () => Promise<void> | void;
}) {
  const [replacing, setReplacing] = useState(false);
  const [newKey, setNewKey] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [live, setLive] = useState<ProviderModel[]>([]);
  // Bumped after the key changes, to load the list that key can use.
  const [keyVersion, setKeyVersion] = useState(0);
  const envOnly = provider.hasEnvKey && !provider.hasStoredKey;

  // The models the saved key can use, for suggestions when adding one.
  useEffect(() => {
    let active = true;
    fetchProviderModels(provider.id)
      .then((list) => {
        if (active) setLive(list.models);
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [provider.id, keyVersion]);

  async function run(action: () => Promise<unknown>) {
    setBusy(true);
    setError(null);
    try {
      await action();
      await onChanged();
      return true;
    } catch (err) {
      setError((err as Error).message);
      return false;
    } finally {
      setBusy(false);
    }
  }

  async function saveKey(e: React.FormEvent) {
    e.preventDefault();
    if (!newKey.trim()) return;
    if (await run(() => saveProvider(provider.id, { apiKey: newKey.trim() }))) {
      setNewKey("");
      setReplacing(false);
      forgetProviderModels(provider.id);
      setKeyVersion((v) => v + 1);
    }
  }

  return (
    <div className="rounded-xl border border-line bg-canvas overflow-hidden">
      <div className="flex items-center gap-3 px-4 py-3 border-b border-line">
        <ProviderIcon id={provider.id} />
        <div className="min-w-0 flex-1">
          <div className="font-medium text-ink">{provider.name}</div>
          {envOnly && (
            <div className="text-label text-ink-secondary">
              Included with your Escribot plan. Add your own key to remove plan limits.
            </div>
          )}
        </div>
        {busy && <Loader2 className="w-4 h-4 animate-spin text-ink-muted" />}
        {provider.hasStoredKey && (
          <button
            type="button"
            disabled={busy}
            onClick={() => {
              const message = provider.hasEnvKey
                ? `Remove your saved ${provider.name} API key and model list? Escribot's own ${provider.name} key is used again only while you have no API key of your own.`
                : `Remove ${provider.name} and its saved API key?`;
              if (window.confirm(message)) {
                void run(() => removeProvider(provider.id));
              }
            }}
            aria-label={`Remove ${provider.name}`}
            className="p-1.5 rounded-lg text-ink-muted hover:text-ink hover:bg-subtle cursor-pointer disabled:opacity-50"
          >
            <Trash2 className="w-4 h-4" />
          </button>
        )}
      </div>

      <div className="px-4 py-3 space-y-4">
        <div>
          <div className="text-label font-medium text-ink-secondary mb-1">API key</div>
          {replacing ? (
            <form onSubmit={saveKey} className="flex flex-col sm:flex-row gap-2">
              <input
                type="password"
                autoFocus
                autoComplete="off"
                aria-label={`New ${provider.name} API key`}
                value={newKey}
                onChange={(e) => setNewKey(e.target.value)}
                placeholder={`Paste a new ${provider.name} API key`}
                className="flex-1 min-w-0 px-3 py-2 rounded-lg bg-surface border border-line-strong text-label font-mono text-ink"
              />
              <div className="flex gap-2 justify-end">
                <button
                  type="button"
                  onClick={() => {
                    setReplacing(false);
                    setNewKey("");
                  }}
                  className="px-3 py-2 rounded-lg text-label text-ink-secondary hover:bg-subtle cursor-pointer"
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  disabled={busy || !newKey.trim()}
                  className="px-3 py-2 rounded-lg bg-accent hover:bg-accent-hover text-accent-fg text-label font-semibold cursor-pointer disabled:opacity-50"
                >
                  Save key
                </button>
              </div>
            </form>
          ) : (
            <div className="flex items-center justify-between gap-3">
              <span className="font-mono text-label text-ink truncate">
                {provider.maskedStoredKey ?? "Escribot's key"}
              </span>
              <button
                type="button"
                onClick={() => setReplacing(true)}
                className="shrink-0 text-label font-medium text-accent hover:underline cursor-pointer"
              >
                {provider.hasStoredKey ? "Replace" : "Add your key"}
              </button>
            </div>
          )}
        </div>

        <ModelList
          providerId={provider.id}
          models={provider.models}
          available={live}
          disabled={busy}
          onChange={(models) => run(() => saveProvider(provider.id, { models }))}
        />

        {error && (
          <p role="alert" className="text-body" style={{ color: "var(--status-danger)" }}>
            {error}
          </p>
        )}
      </div>
    </div>
  );
}

/* ---------- A provider's model list ---------- */

function ModelList({
  providerId,
  models,
  available = [],
  disabled = false,
  onChange,
}: {
  providerId: AIProviderId;
  models: string[];
  /** The models the provider offers now, newest first, suggested as the user types. */
  available?: ProviderModel[];
  disabled?: boolean;
  /** Resolves to whether the new list was kept; a typed model is cleared only then. */
  onChange: (models: string[]) => boolean | Promise<boolean>;
}) {
  const inputId = useId();
  const listId = useId();
  const [draft, setDraft] = useState("");
  const [error, setError] = useState<string | null>(null);

  async function add() {
    const model = draft.trim();
    if (!model) return;
    const problem =
      modelShapeError(providerId, model) ??
      (models.includes(model) ? "That model is already listed." : null) ??
      (models.length >= MAX_MODELS ? `A provider can list up to ${MAX_MODELS} models.` : null);
    if (problem) {
      setError(problem);
      return;
    }
    setError(null);
    if (await onChange([...models, model])) setDraft("");
  }

  return (
    <div>
      <div className="text-label font-medium text-ink-secondary mb-1.5">Models ({models.length})</div>
      <ul className="space-y-1.5">
        {models.map((m) => (
          <li
            key={m}
            className="flex items-center justify-between gap-2 pl-3 pr-1.5 py-1.5 rounded-lg bg-subtle"
          >
            <span className="font-mono text-label text-ink truncate">{m}</span>
            <button
              type="button"
              disabled={disabled || models.length <= 1}
              title={models.length <= 1 ? "A provider needs at least one model" : undefined}
              onClick={() => void onChange(models.filter((x) => x !== m))}
              aria-label={`Remove ${m}`}
              className="p-1 rounded-md text-ink-muted hover:text-ink hover:bg-surface cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed"
            >
              <X className="w-3.5 h-3.5" />
            </button>
          </li>
        ))}
      </ul>
      <div className="flex gap-2 mt-2">
        <label htmlFor={inputId} className="sr-only">
          Add a model
        </label>
        <input
          id={inputId}
          type="text"
          list={available.length > 0 ? listId : undefined}
          value={draft}
          disabled={disabled}
          onChange={(e) => {
            setDraft(e.target.value);
            setError(null);
          }}
          onKeyDown={(e) => {
            if (e.key === "Enter") {
              e.preventDefault();
              void add();
            }
          }}
          placeholder={providerId === "openrouter" ? "vendor/model" : "Model name"}
          className="flex-1 min-w-0 px-3 py-1.5 rounded-lg bg-surface border border-line-strong text-label font-mono text-ink"
        />
        <button
          type="button"
          disabled={disabled || !draft.trim()}
          onClick={() => void add()}
          className="px-3 py-1.5 rounded-lg border border-line-strong text-label font-medium text-ink hover:bg-subtle cursor-pointer disabled:opacity-50"
        >
          Add
        </button>
      </div>
      {available.length > 0 && (
        <datalist id={listId}>
          {available
            .filter((m) => !models.includes(m.id))
            .map((m) => (
              <option key={m.id} value={m.id}>
                {m.name === m.id ? undefined : m.name}
              </option>
            ))}
        </datalist>
      )}
      {error && (
        <p className="text-label mt-1.5" style={{ color: "var(--status-danger)" }}>
          {error}
        </p>
      )}
    </div>
  );
}
