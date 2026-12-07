use super::{box_review::BoxReview, FilePatch, PatchText};
#[cfg(feature = "gtk-client")]
use super::Canvas;
pub(super) use code_flow_core::review_layout::{Graph, GraphNode, GraphRelated};
use code_flow_core::review_layout::ReviewLayout;
#[cfg(feature = "gtk-client")]
use gtk::prelude::*;
use std::collections::HashMap;
use std::ops::{Deref, DerefMut};
#[cfg(feature = "gtk-client")]
use std::rc::Rc;

#[cfg(feature = "gtk-client")]
pub(super) fn legend() -> gtk::Box {
    let key = gtk::Box::new(gtk::Orientation::Horizontal, 12);
    for (label, tip) in [
        ("Call", "The caller invokes the method at the arrowhead."),
        (
            "Return",
            "The called method sends a result or error back to the caller.",
        ),
        (
            "Selected file",
            "The outlined file is the current selection.",
        ),
    ] {
        let entry = gtk::Box::new(gtk::Orientation::Horizontal, 4);
        let sample = gtk::DrawingArea::new();
        sample.set_size_request(24, 16);
        sample.set_valign(gtk::Align::Center);
        sample.connect_draw(move |widget, ctx| {
            let returning = label == "Return";
            let color = crate::theme::color(widget, if returning { "muted" } else { "accent" });
            ctx.set_source_rgba(color.red(), color.green(), color.blue(), 1.0);
            ctx.set_line_width(2.0);
            if label == "Selected file" {
                ctx.rectangle(4.0, 3.0, 16.0, 10.0);
                let _ = ctx.stroke();
            } else {
                if returning {
                    ctx.translate(24.0, 0.0);
                    ctx.scale(-1.0, 1.0);
                    ctx.set_dash(&[4.0, 3.0], 0.0);
                }
                ctx.move_to(1.0, 8.0);
                ctx.line_to(18.0, 8.0);
                let _ = ctx.stroke();
                ctx.move_to(16.0, 4.0);
                ctx.line_to(23.0, 8.0);
                ctx.line_to(16.0, 12.0);
                ctx.close_path();
                let _ = ctx.fill();
            }
            glib::Propagation::Proceed
        });
        entry.pack_start(&sample, false, false, 0);
        entry.pack_start(&gtk::Label::new(Some(label)), false, false, 0);
        entry.set_tooltip_text(Some(tip));
        key.pack_start(&entry, false, false, 0);
    }
    key.show_all();
    key.set_no_show_all(true);
    key
}

pub(super) struct ReviewFlow {
    layout: ReviewLayout,
    pub changes: super::flow_changes::ChangeIndex,
    pub box_reviews: Vec<Vec<BoxReview>>,
}

impl Deref for ReviewFlow {
    type Target = ReviewLayout;

    fn deref(&self) -> &ReviewLayout {
        &self.layout
    }
}

impl DerefMut for ReviewFlow {
    fn deref_mut(&mut self) -> &mut ReviewLayout {
        &mut self.layout
    }
}

impl ReviewFlow {
    pub(super) fn load(
        bytes: &[u8],
        merge: &str,
        head: &str,
        paths: &HashMap<String, usize>,
        files: &[FilePatch],
        patches: &[PatchText],
    ) -> Result<Self, String> {
        let mut flow = Self::parse(bytes, merge, head, paths)?;
        flow.box_reviews = BoxReview::for_flows(
            &flow.graphs,
            &flow.titles,
            files,
            patches,
            paths,
            merge,
            head,
        );
        // Runtime translation links must not change previously saved box approvals.
        flow.changes =
            super::flow_changes::ChangeIndex::load(&mut flow, merge, head, paths, files, patches);
        Ok(flow)
    }

    pub(super) fn parse(bytes: &[u8], merge: &str, head: &str, paths: &HashMap<String, usize>) -> Result<Self, String> {
        Ok(Self {
            layout: ReviewLayout::parse(bytes, merge, head, paths)?,
            changes: Default::default(),
            box_reviews: Vec::new(),
        })
    }
}

pub(crate) fn validate_review(
    bytes: &[u8],
    review: &crate::backend::Review,
) -> Result<(), String> {
    let paths = review
        .files
        .iter()
        .enumerate()
        .map(|(i, f)| (f.path.clone(), i))
        .collect();
    ReviewLayout::parse(bytes, &review.merge, &review.head, &paths).map(|_| ())
}


#[cfg(feature = "gtk-client")]
impl Canvas {
    /// Older installations stored exact box keys. Rebuild that comparison's
    /// catalog from its saved diagram and Git objects before opening a newer head.
    pub fn restore_earlier_box_approvals(
        root: &std::path::Path,
        review: &crate::backend::Review,
        cancel: &std::sync::atomic::AtomicBool,
    ) -> Result<(), String> {
        let current = super::progress::Progress::open(&review.scope, &review.merge, &review.head)?;
        let Some((merge, head)) = current
            .uncatalogued_comparison()
            .map_err(|e| e.to_string())?
        else {
            return Ok(());
        };
        let Some(bundle) = crate::backend::authored::cached_comparison(&merge, &head)? else {
            return Ok(());
        };
        let files = crate::backend::historical_patches(root, &merge, &head, cancel)?;
        let paths = files
            .iter()
            .enumerate()
            .map(|(i, f)| (f.path.clone(), i))
            .collect();
        let patches = files
            .iter()
            .map(|f| super::patch_text(&f.patch))
            .collect::<Vec<_>>();
        let flow = ReviewFlow::load(&bundle, &merge, &head, &paths, &files, &patches)?;
        super::progress::Progress::open(&review.scope, &merge, &head)?
            .reconcile_boxes(&flow.box_reviews, &files)
            .map_err(|e| e.to_string())?;
        Ok(())
    }

    pub(super) fn toggle_review_flow(
        self: &Rc<Self>,
        button: &gtk::Button,
        merge: &str,
        head: &str,
    ) {
        if self.flow.borrow().is_some() {
            self.flow.take();
            button.set_label("Import flow JSON");
            self.clear_selection();
            self.active.set(None);
            self.render();
            self.pan_to((0.0, 0.0));
            return;
        }
        let parent = self
            .widget
            .toplevel()
            .and_then(|w| w.downcast::<gtk::Window>().ok());
        let chooser = gtk::FileChooserDialog::with_buttons(
            Some("Open Flowgen PR review"),
            parent.as_ref(),
            gtk::FileChooserAction::Open,
            &[
                ("Cancel", gtk::ResponseType::Cancel),
                ("Open", gtk::ResponseType::Ok),
            ],
        );
        let path = (chooser.run() == gtk::ResponseType::Ok)
            .then(|| chooser.filename())
            .flatten();
        chooser.close();
        if let Some(path) = path {
            match std::fs::read(path)
                .map_err(|e| e.to_string())
                .and_then(|bytes| {
                    ReviewFlow::load(&bytes, merge, head, &self.paths, &self.files, &self.patches)
                }) {
                Ok(flow) => {
                    self.flow.replace(Some(flow));
                    button.set_label("Back to folders");
                    self.clear_selection();
                    self.active.set(None);
                    self.render();
                    self.pan_to((0.0, 0.0));
                }
                Err(message) => {
                    let dialog = gtk::MessageDialog::new(
                        parent.as_ref(),
                        gtk::DialogFlags::MODAL,
                        gtk::MessageType::Error,
                        gtk::ButtonsType::Close,
                        &message,
                    );
                    dialog.run();
                    dialog.close();
                }
            }
        }
    }
}
