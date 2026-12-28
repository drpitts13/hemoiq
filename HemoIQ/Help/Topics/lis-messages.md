# LIS message log

**Tools → LIS Message Log** has two tabs. **Outbound** lists the HL7 result messages HemoIQ wrote to the LIS outbound folder, newest first, and any that failed. **Inbound** lists the patient and order messages HemoIQ read from the inbound folder.

## Outbound

Columns:

- **When**: when the message was written, or when writing it failed.
- **Outcome**: Sent or Failed.
- **Accession**: the specimen.
- **Trigger**: confirmed, cleared, or manual (**Send to LIS** on the Reports tab).
- **Status**: the result status in the message. F is final. C is corrected (an amended identification, or a withdrawal).
- **Control id** and **File**: the message control id (MSH-10) and the file name, which is the control id followed by .hl7.
- **Operator**: the Windows login.
- **Error**: why a failed message was not written.

The log comes from the audit trail. It records the control id and file name, not the message content. To send a failed result again, fix the folder in **Tools → Preferences** if needed, then open the specimen on the Reports tab and choose **Send to LIS**. **Refresh** reads the log again. **Help** opens this chapter.

When **Also write a FHIR R4 bundle (.json) beside each HL7 result** is on in Preferences, each result is also written as a FHIR R4 Bundle file with the same control id and the extension .json: a DiagnosticReport (final, corrected, or entered-in-error for a withdrawal), one Observation per antibody (the case of the name is kept, so anti-K and anti-k stay different), Observations for the antigen-negative requirement, confirmed-by and reviewed-by, and the Patient and Specimen. If the HL7 file cannot be written, the FHIR file is removed too. Nothing is written from the training workspace. The report states that the results are evidence for trained staff, not a diagnosis.

## Inbound

Set **HL7 inbound folder** in Preferences. HemoIQ reads `.hl7`, `.txt` and `.msg` files there every 30 seconds while it is unlocked, or at once with **Read inbound now**. There is no network listener: your interface engine drops files into the folder. Each file holds one HL7 v2 message, with any delimiters and escape sequences the message declares.

- **ADT^A01, A04, A08** add or update the patient: name, date of birth and sex from PID, with the MRN taken from the PID-3 identifier of type MR (or the first one). Blank fields keep what HemoIQ already has, and blood bank fields (antibody history, antigen-negative requirements, comments) are never changed.
- **ORM^O01** and **OML^O21** add the specimen (accession from SPM-2, OBR-3 or ORC-3) with its MRN, specimen type, collection and receipt times, ordering provider, location and encounter. ORC-1 CA, OC or DC cancels an open investigation.
- A message that would change a specimen with a confirmed identification, or a locked specimen, is refused: HemoIQ never overwrites a confirmed specimen. So is an order whose MRN differs from the specimen's.
- Every change goes through the same checks, permission (record results) and audit entries as typing it in. A message is applied whole or not at all.

HemoIQ writes an acknowledgement for each file to the `ack` subfolder (MSA AA accepted, AE refused, AR not understood or not supported, with an ERR segment that says why) and moves the file to `processed` or `error`.

The **Inbound** tab shows when each message was read, the outcome, the message type, accession, control id, file, operator, and the changes made or the error. Orders create specimens for the lab to work up; they never record results or confirm anything.
