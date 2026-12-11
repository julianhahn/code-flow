// Small, entirely fictional offline review for the connected-map stories.
const sources = {};
const patches = {};
function box(id, depth, file, summary, steps) {
  sources[file] = steps.map(row => row[2]);
  patches[file] = "@@ -0,0 +1," + steps.length + " @@\n" + sources[file].map(line => "+" + line).join("\n");
  return {id, title:id, depth, file, summary,
    anchors:steps.map(([kind,show],index) => ({kind,show,line:index+1}))};
}
const severity = "Resolve severity";
const check = "Check invoice";
const report = "Prepare report";
const validate = "Validate import";
function pair(from, to, fromAnchor, label, result) {
  return [{from,to,fromAnchor,label,kind:"call"}, {from:to,to:from,label:result,kind:"return"}];
}
function flow(nodes, edges=[]) { return {graph:{nodes,edges}}; }
export default {
  number:42, author:"alex", head:"demo",
  title:"Explain invoice checks in plain words",
  lead:"People importing an invoice can see which problems need a correction and which ones are safe to ignore.",
  example:"A missing reference used to stop the import. Now the invoice is accepted with a warning. A missing total still blocks it.",
  note:"Invoices that have already been imported keep their original result.",
  stages:[
    ["Check the imported invoice","Decide whether the invoice can be saved and prepare the report."],
    ["Prioritize findings","Show blocking errors before warnings."],
    ["Explain the result","Tell the reader when to request a correction."],
    ["Other changed files","Review the import test."]
  ],
  flows:[
    flow([box("Show result",0,"message.js","Display the next action.",[
      ["return","Ask for a correction if blocked",'export const message = blocked => blocked ? "Request a correction" : "Imported";']])]),
    flow([
      box(validate,0,"import.js","Check the invoice and show each problem.",[
        ["call","Decide whether to block the import","const blocked = check(issues);"],
        ["call","Collect details for the reader","const report = prepare(issues);"]]),
      box(check,1,"check.js","A single error stops the import.",[
        ["call","Look for a blocking error",'export const check = items => items.some(item => severity(item) === "error");']]),
      box(report,1,"report.js","Include warnings in the report.",[
        ["call","Label each issue","export const prepare = items => items.map(item => [item.message, severity(item)]);"]]),
      box(severity,2,"severity.js","A missing reference is a warning. Other issues block the import.",[
        ["if","Check the issue code","export const severity = item =>"],
        ["return","Allow a missing reference",'  item.code === "reference" ? "warning" : "error";']])
    ],[
      ...pair(validate,check,0,"Issues","Whether to block the import"),
      ...pair(validate,report,1,"Issues","Labeled findings"),
      ...pair(check,severity,0,"Issue","Severity for the blocking check"),
      ...pair(report,severity,0,"Issue","Severity for the report")
    ]),
    flow([box("Order findings",0,"sort.js","Show blocking errors first.",[
      ["return","Sort by severity","export const order = rows => rows.toSorted((a,b) => a[1].localeCompare(b[1]));"]])])
  ],
  sources, patches,
  files:[{path:"test/import.js",patch:'@@ -0,0 +1 @@\n+assert.equal(check([{code:"reference"}]), false);'}],
  findings:[{title:"Check how missing issue codes are handled",detail:"An issue without a code blocks the import. Confirm this is intended.",target:{flow:1,node:3,step:1}}]
};
