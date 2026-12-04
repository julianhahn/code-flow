use pulldown_cmark::{Event, Options, Parser, Tag, TagEnd};
use serde::Serialize;

#[derive(Default, Serialize)]
struct Run {
    text: String,
    style: u8,
}

#[derive(Default, Serialize)]
struct Block {
    kind: &'static str,
    runs: Vec<Run>,
    table: Vec<Vec<Vec<Run>>>,
}

pub(super) fn blocks(text: &str) -> serde_json::Value {
    let mut result = Vec::new();
    let mut block = Block {
        kind: "text",
        ..Default::default()
    };
    let mut style = 0;
    let mut lists = Vec::new();
    let flush = |result: &mut Vec<Block>, block: &mut Block| {
        if !block.runs.is_empty() || !block.table.is_empty() {
            result.push(std::mem::replace(
                block,
                Block {
                    kind: "text",
                    ..Default::default()
                },
            ));
        }
    };
    for event in Parser::new_ext(
        text,
        Options::ENABLE_TABLES | Options::ENABLE_STRIKETHROUGH | Options::ENABLE_TASKLISTS,
    ) {
        let run = match event {
            Event::Text(text) | Event::Html(text) | Event::InlineHtml(text) => {
                Some((text.into_string(), style))
            }
            Event::Code(text) => Some((text.into_string(), style | 8)),
            Event::SoftBreak => Some((" ".into(), style)),
            Event::HardBreak => Some(("\n".into(), style)),
            Event::TaskListMarker(checked) => {
                Some((if checked { "☑ " } else { "☐ " }.into(), style))
            }
            Event::Start(Tag::Strong) => {
                style |= 1;
                None
            }
            Event::Start(Tag::Emphasis) => {
                style |= 2;
                None
            }
            Event::Start(Tag::Strikethrough) => {
                style |= 4;
                None
            }
            Event::End(TagEnd::Strong) => {
                style &= !1;
                None
            }
            Event::End(TagEnd::Emphasis) => {
                style &= !2;
                None
            }
            Event::End(TagEnd::Strikethrough) => {
                style &= !4;
                None
            }
            Event::Start(Tag::Heading { .. }) => {
                flush(&mut result, &mut block);
                block.kind = "heading";
                None
            }
            Event::Start(Tag::CodeBlock(_) | Tag::HtmlBlock) => {
                flush(&mut result, &mut block);
                block.kind = "code";
                None
            }
            Event::Start(Tag::Table(_)) => {
                flush(&mut result, &mut block);
                block.kind = "table";
                None
            }
            Event::Start(Tag::TableHead | Tag::TableRow) => {
                block.table.push(Vec::new());
                None
            }
            Event::End(TagEnd::TableCell) => {
                if let Some(row) = block.table.last_mut() {
                    row.push(std::mem::take(&mut block.runs));
                }
                None
            }
            Event::Start(Tag::List(start)) => {
                lists.push(start);
                None
            }
            Event::End(TagEnd::List(_)) => {
                lists.pop();
                None
            }
            Event::Start(Tag::Item) => {
                flush(&mut result, &mut block);
                let mut prefix = "  ".repeat(lists.len().saturating_sub(1));
                if let Some(Some(number)) = lists.last_mut() {
                    prefix.push_str(&format!("{number}. "));
                    *number = number.saturating_add(1);
                } else {
                    prefix.push_str("• ");
                }
                Some((prefix, 0))
            }
            Event::Start(Tag::BlockQuote(_)) => {
                flush(&mut result, &mut block);
                block.kind = "quote";
                None
            }
            Event::End(
                TagEnd::Paragraph
                | TagEnd::Item
                | TagEnd::CodeBlock
                | TagEnd::HtmlBlock
                | TagEnd::Heading(_)
                | TagEnd::Table
                | TagEnd::BlockQuote(_),
            ) => {
                flush(&mut result, &mut block);
                None
            }
            _ => None,
        };
        if let Some((text, style)) = run {
            block.runs.push(Run { text, style });
        }
    }
    flush(&mut result, &mut block);
    serde_json::to_value(result).unwrap()
}

#[test]
fn emits_styled_runs_literal_html_and_table_cells() {
    let result = blocks("**Payable** is `totalGross`.\n\n| VAT | Total |\n| --- | --- |\n| 22% | €4.99 |\n\n<div>Example</div>");
    assert_eq!(result[0]["runs"][0]["style"], 1);
    assert_eq!(result[0]["runs"][2]["style"], 8);
    assert_eq!(result[1]["table"][1][1][0]["text"], "€4.99");
    assert_eq!(result[2]["kind"], "code");
}
