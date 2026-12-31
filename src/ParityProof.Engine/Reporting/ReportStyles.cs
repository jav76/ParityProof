namespace ParityProof.Engine.Reporting;

internal static class ReportStyles
{
    // On screen, each variable has the value of the app's color token with the same name. HtmlReportThemeTests compares
    // them. On paper, marks get a dark edge, because the status colors are too light for white paper.
    public const string CSS =
        """
            :root {
              color-scheme: dark;
              --surface-window: #161616;
              --surface-panel: #1D1D1D;
              --surface-raised: #282828;
              --line: #3A3A3A;
              --text-primary: #F2F2F0;
              --text-secondary: #B4B4B0;
              --text-muted: #949490;
              --status-verified: #3D9A74;
              --status-partial: #D6A32A;
              --status-missing: #E4572E;
              --status-corrupt: #B07BE8;
              --status-not-checked: #C8C8C4;
            }
            body { font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; line-height: 1.45; background: var(--surface-window); color: var(--text-primary); margin: 0; padding: 2rem; }
            .container { max-width: 1100px; margin: 0 auto; }
            h2 { font-size: 1.25rem; margin: 2rem 0 0.75rem; }
            code { font-family: ui-monospace, Consolas, monospace; font-size: 0.85rem; }
            .supporting { color: var(--text-secondary); }
            .muted { color: var(--text-muted); }
            .verdict { background: var(--surface-panel); border-left: 10px solid var(--status-not-checked); padding: 1.25rem 1.5rem; }
            .verdict.safe { border-color: var(--status-verified); }
            .verdict.partial { border-color: var(--status-partial); }
            .verdict.unsafe { border-color: var(--status-missing); }
            .verdict h1 { font-size: 2rem; line-height: 1.1; margin: 0; }
            .verdict p { margin: 0.5rem 0 0; overflow-wrap: anywhere; }
            .backup { background: var(--surface-panel); border: 1px solid var(--line); padding: 0.75rem 1rem; margin-bottom: 0.5rem; break-inside: avoid; }
            .backup h3 { font-size: 1rem; font-weight: 600; margin: 0; overflow-wrap: anywhere; }
            .backup p { margin: 0 0 0.5rem; color: var(--text-secondary); font-variant-numeric: tabular-nums; }
            .strip { display: block; max-width: 100%; height: auto; }
            .legend { display: flex; flex-wrap: wrap; gap: 0.25rem 1.5rem; }
            .mark { width: 10px; height: 16px; vertical-align: -3px; margin-right: 0.35rem; overflow: visible; }
            .verified { fill: var(--status-verified); }
            .partial { fill: var(--status-partial); }
            .missing { fill: var(--status-missing); }
            .corrupt { fill: var(--status-corrupt); }
            .not-checked { fill: var(--status-not-checked); }
            .meta-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 0.5rem; margin: 2rem 0; }
            .card { background: var(--surface-panel); padding: 0.75rem 1rem; border: 1px solid var(--line); color: var(--text-secondary); break-inside: avoid; }
            .card .val { font-size: 1.5rem; font-weight: 600; color: var(--text-primary); margin-top: 0.25rem; }
            table { width: 100%; border-collapse: collapse; background: var(--surface-panel); margin-top: 1rem; }
            tr { break-inside: avoid; }
            th, td { padding: 0.6rem 0.75rem; text-align: left; vertical-align: top; border-bottom: 1px solid var(--line); }
            td:first-child, td:last-child { overflow-wrap: anywhere; }
            td:first-child { min-width: 16rem; }
            th { background: var(--surface-window); font-weight: 600; color: var(--text-secondary); }
            .status { white-space: nowrap; }
            .badge { display: inline-block; padding: 0.15rem 0.5rem; border: 1px solid var(--line); background: var(--surface-raised); font-size: 0.8rem; }
            .dest-line { margin: 0.15rem 0; }
            .dest-label { color: var(--text-secondary); word-break: break-all; }
            @media print {
              :root {
                color-scheme: light;
                --surface-window: #FFFFFF;
                --surface-panel: #FFFFFF;
                --surface-raised: #FFFFFF;
                --line: #949490;
                --text-primary: #161616;
                --text-secondary: #3A3A3A;
                --text-muted: #5A5A5A;
              }
              body { padding: 0; font-size: 0.85rem; }
              td:first-child { min-width: 0; }
              .verified, .partial, .missing, .corrupt, .not-checked { stroke: var(--text-primary); stroke-width: 0.5px; vector-effect: non-scaling-stroke; }
            }
        """;
}
