import { Navigation } from "@decky/ui";
import { ReactNode } from "react";

// Markdown drawn as React elements, never as HTML, as the plugin runs with all of Steam's rights: headings,
// paragraphs, lists, quotes, code, rules, and bold, italic, struck, code and links within lines

const LINK_COLOR = "#1a9fff";

/** Bold, italic, struck, code and links within a line */
function inline(text: string, key = 0): ReactNode[] {
  const pattern = /(`[^`]+`)|(\*\*[^*]+\*\*|__[^_]+__)|(~~[^~]+~~)|(\*[^*\s][^*]*\*|_[^_\s][^_]*_)|(\[[^\]]+\]\([^)\s]+\))|(https?:\/\/[^\s<>()]+)/;
  const parts: ReactNode[] = [];
  let rest = text;

  while (rest) {
    const match = pattern.exec(rest);

    if (!match) {
      parts.push(rest);
      break;
    }

    if (match.index > 0) parts.push(rest.slice(0, match.index));

    const [token] = match;
    const k = `${key}-${parts.length}`;

    if (match[1]) {
      parts.push(
        <code key={k} style={{ background: "#ffffff1a", borderRadius: "3px", padding: "0 4px", fontSize: "0.9em" }}>
          {token.slice(1, -1)}
        </code>,
      );
    } else if (match[2]) {
      parts.push(<strong key={k}>{inline(token.slice(2, -2), key + 1)}</strong>);
    } else if (match[3]) {
      parts.push(<s key={k}>{inline(token.slice(2, -2), key + 1)}</s>);
    } else if (match[4]) {
      parts.push(<em key={k}>{inline(token.slice(1, -1), key + 1)}</em>);
    } else {
      const [, label, url] = match[5] ? /^\[([^\]]+)\]\(([^)\s]+)\)$/.exec(token)! : [token, token, token];
      parts.push(<Link key={k} url={url}>{match[5] ? inline(label, key + 1) : label}</Link>);
    }

    rest = rest.slice(match.index + token.length);
  }

  return parts;
}

/** Opens in Steam's browser, and only for web addresses */
function Link({ url, children }: { url: string; children: ReactNode }) {
  if (!/^https?:\/\//i.test(url)) return <>{children}</>;

  return (
    <span
      style={{ color: LINK_COLOR, textDecoration: "underline", cursor: "pointer" }}
      onClick={() => Navigation.NavigateToExternalWeb(url)}
    >
      {children}
    </span>
  );
}

const HEADING_SIZES = ["1.5em", "1.3em", "1.15em", "1em", "1em", "1em"];

export function Markdown({ text }: { text: string }) {
  const lines = text.replace(/\r\n?/g, "\n").split("\n");
  const blocks: ReactNode[] = [];
  let i = 0;

  const isBlockStart = (line: string) => /^(#{1,6}\s|```|>|\s*([-*+]|\d+[.)])\s|\s*([-*_])(\s*\3){2,}\s*$)/.test(line);

  while (i < lines.length) {
    const line = lines[i];
    const key = blocks.length;

    if (!line.trim()) {
      i++;
      continue;
    }

    const heading = /^(#{1,6})\s+(.*?)\s*#*\s*$/.exec(line);

    if (heading) {
      blocks.push(
        <div key={key} style={{ fontSize: HEADING_SIZES[heading[1].length - 1], fontWeight: "bold", color: "#fff", margin: "4px 0" }}>
          {inline(heading[2])}
        </div>,
      );
      i++;
      continue;
    }

    if (line.startsWith("```")) {
      const code: string[] = [];

      for (i++; i < lines.length && !lines[i].startsWith("```"); i++) code.push(lines[i]);
      i++;

      blocks.push(
        <pre
          key={key}
          style={{ background: "#ffffff1a", borderRadius: "4px", padding: "8px 12px", margin: 0, whiteSpace: "pre-wrap", fontSize: "0.9em" }}
        >
          {code.join("\n")}
        </pre>,
      );
      continue;
    }

    if (/^\s*([-*_])(\s*\1){2,}\s*$/.test(line)) {
      blocks.push(<div key={key} style={{ height: "1px", background: "#ffffff26", margin: "4px 0" }} />);
      i++;
      continue;
    }

    if (line.startsWith(">")) {
      const quote: string[] = [];

      for (; i < lines.length && lines[i].startsWith(">"); i++) quote.push(lines[i].replace(/^>\s?/, ""));

      blocks.push(
        <div key={key} style={{ borderLeft: "3px solid #ffffff40", paddingLeft: "12px", opacity: 0.85 }}>
          <Markdown text={quote.join("\n")} />
        </div>,
      );
      continue;
    }

    const item = /^\s*([-*+]|\d+[.)])\s+/;

    if (item.test(line)) {
      const ordered = /^\s*\d/.test(line);
      const items: string[] = [];

      for (; i < lines.length && (item.test(lines[i]) || (lines[i].trim() && /^\s{2,}/.test(lines[i]))); i++) {
        if (item.test(lines[i])) items.push(lines[i].replace(item, ""));
        else items[items.length - 1] += ` ${lines[i].trim()}`;
      }

      const List = ordered ? "ol" : "ul";

      blocks.push(
        <List key={key} style={{ margin: 0, paddingLeft: "24px" }}>
          {items.map((text, index) => (
            <li key={index}>{inline(text)}</li>
          ))}
        </List>,
      );
      continue;
    }

    // A paragraph runs to a blank line or another kind of block; a line ending in two spaces breaks
    const paragraph: string[] = [];

    for (; i < lines.length && lines[i].trim() && (paragraph.length === 0 || !isBlockStart(lines[i])); i++) {
      paragraph.push(lines[i]);
    }

    blocks.push(
      <p key={key} style={{ margin: 0 }}>
        {paragraph.flatMap((text, index) => [
          ...(index > 0 ? [/\s{2,}$/.test(paragraph[index - 1]) ? <br key={`br${index}`} /> : " "] : []),
          ...inline(text.trim(), index * 100),
        ])}
      </p>,
    );
  }

  return <div style={{ display: "flex", flexDirection: "column", gap: "10px", lineHeight: 1.5 }}>{blocks}</div>;
}
