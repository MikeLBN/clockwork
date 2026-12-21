# Translating Clockwork

One file is one language. You don't need to build anything or know any programming.

1. Copy [`lang/_template.json`](lang/_template.json) and name it after your language: `pl.json`, `de.json`, `pt-BR.json`.
2. Fill in `"language"` with the language's own name, for example `"Polski"`. Put your name in `"translators"` if you like.
3. Write the translation between the quotes to the right of each English text. Leave what you skip empty: it stays English.
4. To see it, make a folder called `lang` next to `Clockwork.exe`, put the file in it, start Clockwork and choose your language with the globe in the sidebar.
5. Send the file as a pull request into the `lang` folder. GitHub checks it, and the next release includes it for everyone.

## Good to know

**`{0}`, `{1}`** are filled in by Clockwork: a name, a time, a number. Keep every one of them. Their order can change.

```json
"{0} at {1}": "{0} o {1}"
```

**Texts with a number** take a list, one entry for each plural form of your language. English has two, Polish three, Japanese one:

```json
"{0} days": ["{0} dzień", "{0} dni", "{0} dni"]
```

| Languages | Forms, in this order |
|---|---|
| Most | 1 · everything else |
| French, Brazilian Portuguese | 0 and 1 · everything else |
| Polish | 1 · 2-4, 22-24 … · 5-21, 25-31 … |
| Czech, Slovak | 1 · 2-4 · everything else |
| Russian, Ukrainian, Belarusian, Serbian, Croatian, Bosnian | 1, 21, 31 … · 2-4, 22-24 … · everything else |
| Lithuanian, Latvian, Romanian, Slovenian, Arabic | the order gettext uses |
| Japanese, Chinese, Korean, Vietnamese, Thai, Indonesian, Malay | a single form |

**The four units** (`{0} days`, `{0} hours`, `{0} minutes`, `{0} seconds`) must be the number and then one word. Clockwork also reads them back when somebody types a length of time.

**Dates.** `ddd, MMM d`, `MMM d, yyyy`, `ddd, MMM d, yyyy` and `MMMM yyyy` are layouts, not words. Rearrange them for your language, for example `ddd, d MMM`. Names of days and months come from Windows.

**Typed schedules** such as `every 90 seconds` or `weekdays at 8:30` are understood in English only, so keep those examples in English.

**Program names, `Clockwork` and `Windows`** stay as they are.

## For developers

Texts are written in English in the code: `L.T("Turned on {0}", name)`, or `L.N(n, "{0} task", "{0} tasks")` with a number. After changing one, run `python tools/strings.py`. It updates the template and adds the new texts to every translation.
