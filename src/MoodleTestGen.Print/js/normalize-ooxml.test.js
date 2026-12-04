import assert from "node:assert/strict";
import test from "node:test";
import PizZip from "pizzip";
import {
    countMalformedTextElements,
    normalizeDocxOoxml,
    normalizeXmlPart,
} from "./normalize-ooxml.js";

const W_NS_ATTR = 'xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"';

test("lifts generated runs out of text elements and merges placeholder run properties", () => {
    const input = `<w:document ${W_NS_ATTR}><w:body><w:p><w:r><w:rPr><w:rFonts w:cs="Times New Roman"/><w:color w:val="000000"/><w:sz w:val="24"/></w:rPr><w:t xml:space="preserve"><w:r><w:rPr><w:caps w:val="true"/></w:rPr><w:t xml:space="preserve">Title</w:t></w:r></w:t></w:r></w:p></w:body></w:document>`;

    const output = normalizeXmlPart(input, "word/document.xml");

    assert.equal(countMalformedTextElements(output), 0);
    assert.match(output, /<w:rPr>.*<w:caps w:val="true"\/>.*<w:rFonts w:cs="Times New Roman"\/>.*<w:color w:val="000000"\/>.*<w:sz w:val="24"\/>.*<\/w:rPr>/);
    assert.doesNotMatch(output, /<w:t[^>]*><w:r/);
});

test("keeps generated run properties when template properties conflict", () => {
    const input = `<w:document ${W_NS_ATTR}><w:body><w:p><w:r><w:rPr><w:color w:val="000000"/><w:b/></w:rPr><w:t><w:r><w:rPr><w:color w:val="FFFFFF"/></w:rPr><w:t>Text</w:t></w:r></w:t></w:r></w:p></w:body></w:document>`;

    const output = normalizeXmlPart(input, "word/document.xml");

    assert.equal(countMalformedTextElements(output), 0);
    assert.match(output, /<w:color w:val="FFFFFF"\/>/);
    assert.doesNotMatch(output, /<w:color w:val="000000"\/>/);
    assert.match(output, /<w:b\/>/);
});

test("preserves text and lifted element ordering", () => {
    const input = `<w:document ${W_NS_ATTR}><w:body><w:p><w:r><w:rPr><w:iCs/></w:rPr><w:t xml:space="preserve">before <w:r><w:t>one</w:t></w:r> middle <w:r><w:t>two</w:t></w:r> after</w:t></w:r></w:p></w:body></w:document>`;

    const output = normalizeXmlPart(input, "word/document.xml");

    assert.equal(countMalformedTextElements(output), 0);
    assert.match(output, /before .*one.* middle .*two.* after/);
});

test("preserves sibling run content around a repaired text element", () => {
    const input = `<w:document ${W_NS_ATTR}><w:body><w:p><w:r><w:rPr><w:b/></w:rPr><w:t>Head</w:t><w:br/><w:t xml:space="preserve"><w:r><w:t>Mid</w:t></w:r></w:t><w:t>Tail</w:t></w:r></w:p></w:body></w:document>`;

    const output = normalizeXmlPart(input, "word/document.xml");

    assert.equal(countMalformedTextElements(output), 0);
    assert.match(
        output,
        /<w:r><w:rPr><w:b\/><\/w:rPr><w:t>Head<\/w:t><w:br\/><\/w:r><w:r><w:rPr><w:b\/><\/w:rPr><w:t>Mid<\/w:t><\/w:r><w:r><w:rPr><w:b\/><\/w:rPr><w:t>Tail<\/w:t><\/w:r>/);
});

test("normalizes only word XML parts inside a docx package", () => {
    const malformedDocument = `<w:document ${W_NS_ATTR}><w:body><w:p><w:r><w:t><w:r><w:t>Text</w:t></w:r></w:t></w:r></w:p></w:body></w:document>`;
    const validStyles = `<w:styles ${W_NS_ATTR}/>`;
    const rels = `<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1"/></Relationships>`;
    const customXml = `<root><w:t ${W_NS_ATTR}><w:r><w:t>Do not touch</w:t></w:r></w:t></root>`;

    const zip = new PizZip();
    zip.file("word/document.xml", malformedDocument);
    zip.file("word/styles.xml", validStyles);
    zip.file("word/_rels/document.xml.rels", rels);
    zip.file("customXml/item1.xml", customXml);

    const outputZip = new PizZip(normalizeDocxOoxml(zip.generate({ type: "nodebuffer" })));

    const normalizedDocument = outputZip.file("word/document.xml").asText();
    assert.equal(countMalformedTextElements(normalizedDocument), 0);
    assert.equal(outputZip.file("word/_rels/document.xml.rels").asText(), rels);
    assert.equal(outputZip.file("customXml/item1.xml").asText(), customXml);
});
