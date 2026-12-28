// Draait in de werkdraad van ZetaOffice en bedient LibreOffice.
'use strict';
Module.zetajs.then(zetajs => {
  const css = zetajs.uno.com.sun.star, port = zetajs.mainPort, desktop = css.frame.Desktop.create(zetajs.getUnoComponentContext());
  const value = (Name, Value) => new css.beans.PropertyValue({ Name, Value });
  let model = null, path = '';
  const Pdf = [['com.sun.star.text.TextDocument', 'writer_pdf_Export'], ['com.sun.star.sheet.SpreadsheetDocument', 'calc_pdf_Export'], ['com.sun.star.presentation.PresentationDocument', 'impress_pdf_Export'], ['com.sun.star.drawing.DrawingDocument', 'draw_pdf_Export']];
  const tell = (cmd, more = {}) => port.postMessage({ cmd, ...more });
  const attempt = (text, work) => { try { work(); } catch (error) { console.warn(error); tell('fout', { tekst: text }); } };

  port.onmessage = ({ data: m }) => {
    switch (m.cmd) {
      case 'open': attempt('ZetaOffice cannot read this file.', () => {
        path = m.path;
        // 0: macro's draaien nooit, en koppelingen naar buiten worden niet bijgewerkt.
        model = desktop.loadComponentFromURL('file://' + path, '_default', 0, [value('MacroExecutionMode', new zetajs.Any(zetajs.type.short, 0)), value('UpdateDocMode', new zetajs.Any(zetajs.type.short, 0))]);
        if (!model) throw new Error('leeg');
        model.getCurrentController().getFrame().getContainerWindow().FullScreen = true;
        tell('open');
      }); break;
      case 'stand': try { tell('stand', { gewijzigd: !!model.isModified() }); } catch { } break;
      case 'bewaar': attempt('ZetaOffice cannot save this kind of file. Use Save as pdf.', () => { model.store(); tell('bewaard', { path }); }); break;
      case 'pdf': attempt('Making a pdf did not work.', () => {
        const filter = Pdf.find(([service]) => model.supportsService(service))?.[1] ?? 'writer_pdf_Export', out = '/tmp/fw3/uit.pdf';
        model.storeToURL('file://' + out, [value('FilterName', filter), value('Overwrite', true)]);
        tell('pdf', { path: out });
      }); break;
      case 'schoon': try { model.setModified(false); } catch { } break;
      case 'vuil': try { model.setModified(true); } catch { } break;
    }
  };
  tell('klaar');
});
