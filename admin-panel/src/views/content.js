import React, { useEffect, useState } from "react";
import { api } from "../api";
import { t, num, dateTime } from "../i18n";
import { PageHead, Box, Cols, Col, Form, Input, TextArea, Row, Check, Loading, Empty, ErrorBox, useLoad, useAction, useConfirm, Status } from "../components/ui";

// News tab on /my/messages
export function News() {
	const [rows, err, reload] = useLoad(() => api("/news").then(r => r.data), []);
	const [f, setF] = useState({ subject: "", body: "" });
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	async function remove(n) {
		if (!await ask({ title: t("Delete post"), body: t("Delete \"{subject}\"? It disappears from everyone's News tab.", { subject: n.subject }), confirmText: t("Delete"), danger: true })) return;
		await run(async () => { await api("/news/" + n.id, { method: "DELETE" }); reload(); }, t("Deleted."));
	}
	return (
		<>
			{dialog}
			<PageHead crumbs={[{ label: t("Content") }, { label: t("News") }]} title={t("News")} />
			<Box title={t("New post")}>
				<Form onSubmit={() => run(async () => { await api("/news", { method: "POST", body: f }); setF({ subject: "", body: "" }); reload(); }, t("Posted."))}
					foot={<button className="btn btn-primary" type="submit" disabled={busy || !f.subject.trim() || !f.body.trim()}>{t("Post")}</button>}>
					<Input label={t("Subject")} maxLength={100} value={f.subject} onChange={v => setF({ ...f, subject: v })} />
					<TextArea label={t("Body")} rows={6} maxLength={5000} value={f.body} onChange={v => setF({ ...f, body: v })} />
				</Form>
			</Box>
			<Box title={t("Posted")} flush>
				{err ? <ErrorBox error={err} onRetry={reload} /> : !rows ? <Loading /> : rows.length === 0 ? <Empty>{t("Nothing posted.")}</Empty> : (
					<table className="grid">
						<thead><tr><th>{t("Subject")}</th><th>{t("Body")}</th><th>{t("Posted")}</th><th /></tr></thead>
						<tbody>
							{rows.map(n => (
								<tr key={n.id}>
									<td>{n.subject}</td>
									<td className="small clamp">{n.body}</td>
									<td className="small nowrap">{dateTime(n.created)}</td>
									<td className="actions"><button type="button" className="btn btn-sm" onClick={() => remove(n)}>{t("Delete")}</button></td>
								</tr>
							))}
						</tbody>
					</table>
				)}
			</Box>
		</>
	);
}

// TextFilter's blocked-words.txt + a live test
export function TextFilter() {
	const [d, err, reload] = useLoad(() => api("/textfilter/words"), []);
	const [text, setText] = useState(null);
	const [test, setTest] = useState("");
	const [result, setResult] = useState(null);
	const [run, busy] = useAction();
	useEffect(() => { if (d) setText(d.text); }, [d]);
	const words = text === null ? 0 : text.split("\n").filter(l => l.trim() && !l.trim().startsWith("#")).length;
	return (
		<>
			<PageHead crumbs={[{ label: t("Moderation") }, { label: t("Chat filter") }]} title={t("Chat filter")} sub={d && d.updated ? t("Saved {when}", { when: dateTime(d.updated) }) : null} />
			<Cols>
				<Col>
					<Box title={t("Blocked words")} right={<span className="muted">{t("Entries: {n}", { n: num(words) })}</span>}>
						{err ? <ErrorBox error={err} onRetry={reload} /> : text === null ? <Loading /> : (
							<Form onSubmit={() => run(async () => { await api("/textfilter/words", { method: "PUT", body: { text } }); reload(); }, t("Saved. The filter reloads the list by itself."))}
								foot={<button type="submit" className="btn btn-primary" disabled={busy || text === d.text}>{t("Save")}</button>}>
								<TextArea label="" mono rows={24} value={text} onChange={setText} spellCheck={false} hint={t("One word or phrase per line. Lines starting with # are comments. The syntax is explained at the top of the list.")} />
							</Form>
						)}
					</Box>
				</Col>
				<Col>
					<Box title={t("Test")}>
						<Form onSubmit={() => run(async () => setResult(await api("/textfilter/test", { method: "POST", body: { text: test } })))}
							foot={<button type="submit" className="btn" disabled={busy || !test}>{t("Filter")}</button>}>
							<TextArea label={t("Text")} rows={3} value={test} onChange={setTest} />
						</Form>
						{result && result.data && (
							<table className="kv">
								<tbody>
									<tr><th>{t("Under 13")}</th><td className="mono">{result.data.AgeUnder13}</td></tr>
									<tr><th>{t("13 and over")}</th><td className="mono">{result.data.Age13OrOver}</td></tr>
								</tbody>
							</table>
						)}
						{result && result.risk && [["AgeUnder13", t("Under 13")], ["Age13OrOver", t("13 and over")]].map(([k, label]) => {
							const r = result.risk[k];
							return (
								<div key={k} style={{ marginTop: 12 }}>
									<div>
										<b>{label}</b>{" "}
										<span className="muted">{t("Risk {score} of {max}", { score: r.score, max: r.threshold })}</span>
										{r.wholeMessage && <> · <b>{t("Whole message hidden")}</b></>}
									</div>
									{r.reasons.length > 0 && <ul className="mono" style={{ margin: "4px 0 0", paddingLeft: 18 }}>{r.reasons.map((x, i) => <li key={i}>{x}</li>)}</ul>}
								</div>
							);
						})}
						{result && !result.data && <pre className="log">{JSON.stringify(result, null, 2)}</pre>}
					</Box>
				</Col>
			</Cols>
		</>
	);
}
