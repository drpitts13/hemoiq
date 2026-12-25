# LIS message log

**Tools → LIS Message Log** lists the HL7 result messages HemoIQ wrote to the LIS outbound folder, newest first, and any that failed.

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
