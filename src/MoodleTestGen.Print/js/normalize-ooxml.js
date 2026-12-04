import PizZip from "pizzip";
import { DOMParser, XMLSerializer } from "@xmldom/xmldom";

const W_NS = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
const XML_NS = "http://www.w3.org/XML/1998/namespace";

const ELEMENT_NODE = 1;
const TEXT_NODE = 3;

export function normalizeDocxOoxml(docxBytes) {
    const zip = new PizZip(docxBytes);

    for (const fileName of Object.keys(zip.files)) {
        const file = zip.files[fileName];
        if (file.dir || !isWordXmlPart(fileName)) {
            continue;
        }

        const normalized = normalizeXmlPart(file.asText(), fileName);
        zip.file(fileName, normalized);
    }

    return zip.generate({ type: "nodebuffer" });
}

export function normalizeXmlPart(xml, partName = "unknown.xml") {
    const parser = new DOMParser({
        onError: (level, message) => {
            if (level !== "warning") {
                throw new Error(`Failed to parse ${partName}: ${message}`);
            }
        },
    });

    const doc = parser.parseFromString(xml, "application/xml");

    while (true) {
        const textElement = findTextElementWithElementChildren(doc);
        if (textElement == null) {
            break;
        }

        normalizeMalformedTextElement(doc, textElement, partName);
    }

    assertNoMalformedTextElements(doc, partName);
    return new XMLSerializer().serializeToString(doc);
}

export function countMalformedTextElements(xml) {
    const doc = new DOMParser().parseFromString(xml, "application/xml");
    let count = 0;
    for (const textElement of getWordTextElements(doc)) {
        if (hasElementChildren(textElement)) {
            count++;
        }
    }
    return count;
}

function isWordXmlPart(fileName) {
    return fileName.startsWith("word/")
        && fileName.endsWith(".xml")
        && !fileName.endsWith(".rels");
}

function normalizeMalformedTextElement(doc, textElement, partName) {
    const placeholderRun = textElement.parentNode;
    if (!isElement(placeholderRun, W_NS, "r")) {
        throw new Error(
            `${partName}: found a w:t with child elements outside a containing w:r`);
    }

    const runParent = placeholderRun.parentNode;
    if (runParent == null) {
        throw new Error(`${partName}: found a placeholder w:r without a parent`);
    }

    const outerRunProperties = getDirectChildElement(placeholderRun, W_NS, "rPr");
    const siblings = getRunContentSiblings(placeholderRun, textElement);
    const replacements = [
        ...createRunAround(doc, siblings.before, outerRunProperties),
        ...createReplacementNodes(doc, textElement, outerRunProperties),
        ...createRunAround(doc, siblings.after, outerRunProperties),
    ];

    for (const replacement of replacements) {
        runParent.insertBefore(replacement, placeholderRun);
    }
    runParent.removeChild(placeholderRun);
}

// Splits the run's content (everything but w:rPr) into the nodes before and after the repaired w:t.
function getRunContentSiblings(run, textElement) {
    const before = [];
    const after = [];
    let target = before;
    for (const child of Array.from(run.childNodes)) {
        if (child === textElement) {
            target = after;
        } else if (!isElement(child, W_NS, "rPr")) {
            target.push(child);
        }
    }
    return { before, after };
}

function createRunAround(doc, contentNodes, outerRunProperties) {
    if (contentNodes.length === 0) {
        return [];
    }

    const run = doc.createElementNS(W_NS, "w:r");
    if (outerRunProperties != null) {
        run.appendChild(outerRunProperties.cloneNode(true));
    }
    for (const node of contentNodes) {
        run.appendChild(node.cloneNode(true));
    }
    return [run];
}

function createReplacementNodes(doc, textElement, outerRunProperties) {
    const replacements = [];

    for (const child of Array.from(textElement.childNodes)) {
        if (child.nodeType === TEXT_NODE) {
            if (child.nodeValue?.length) {
                replacements.push(createTextRun(doc, child.nodeValue, outerRunProperties));
            }
            continue;
        }

        if (child.nodeType !== ELEMENT_NODE) {
            continue;
        }

        const cloned = child.cloneNode(true);
        if (isElement(cloned, W_NS, "r")) {
            mergeRunProperties(doc, cloned, outerRunProperties);
        }
        replacements.push(cloned);
    }

    return replacements;
}

function createTextRun(doc, text, outerRunProperties) {
    const run = doc.createElementNS(W_NS, "w:r");
    if (outerRunProperties != null) {
        run.appendChild(outerRunProperties.cloneNode(true));
    }

    const textElement = doc.createElementNS(W_NS, "w:t");
    textElement.setAttributeNS(XML_NS, "xml:space", "preserve");
    textElement.appendChild(doc.createTextNode(text));
    run.appendChild(textElement);

    return run;
}

function mergeRunProperties(doc, run, outerRunProperties) {
    if (outerRunProperties == null) {
        return;
    }

    const innerRunProperties = ensureRunProperties(doc, run);
    const existingKeys = new Set(
        getDirectElementChildren(innerRunProperties).map(runPropertyKey));

    for (const property of getDirectElementChildren(outerRunProperties)) {
        const key = runPropertyKey(property);
        if (existingKeys.has(key)) {
            continue;
        }

        innerRunProperties.appendChild(property.cloneNode(true));
        existingKeys.add(key);
    }
}

function ensureRunProperties(doc, run) {
    const existing = getDirectChildElement(run, W_NS, "rPr");
    if (existing != null) {
        return existing;
    }

    const runProperties = doc.createElementNS(W_NS, "w:rPr");
    run.insertBefore(runProperties, run.firstChild);
    return runProperties;
}

function runPropertyKey(element) {
    return `${element.namespaceURI ?? ""}|${element.localName ?? element.nodeName}`;
}

function findTextElementWithElementChildren(doc) {
    for (const textElement of getWordTextElements(doc)) {
        if (hasElementChildren(textElement)) {
            return textElement;
        }
    }

    return null;
}

function assertNoMalformedTextElements(doc, partName) {
    const malformed = findTextElementWithElementChildren(doc);
    if (malformed != null) {
        throw new Error(`${partName}: w:t still contains child elements after normalization`);
    }
}

function getWordTextElements(doc) {
    return Array.from(doc.getElementsByTagNameNS(W_NS, "t"));
}

function hasElementChildren(node) {
    return Array.from(node.childNodes).some(child => child.nodeType === ELEMENT_NODE);
}

function getDirectChildElement(node, namespaceUri, localName) {
    return getDirectElementChildren(node)
        .find(child => isElement(child, namespaceUri, localName)) ?? null;
}

function getDirectElementChildren(node) {
    return Array.from(node.childNodes)
        .filter(child => child.nodeType === ELEMENT_NODE);
}

function isElement(node, namespaceUri, localName) {
    return node?.nodeType === ELEMENT_NODE
        && node.namespaceURI === namespaceUri
        && node.localName === localName;
}
